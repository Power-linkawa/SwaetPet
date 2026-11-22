using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Overlays.Settings;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace SwaetPet
{
    public enum SwaetSettingsCategory
    {
        Pet,
        Chat,
        Appearance,
        Voice,
        Ai,
        Character,
        Hotkeys,
    }

    /// <summary>
    /// 二级设置侧边栏。设计目标与主面板一致：
    /// 半透明粉玻璃、osu 的 Torus 字体、左侧分类导航、右侧大留白表单。
    ///
    /// 分类从 v0.4 的 15 个原生小节压成 7 个：桌宠 / 对话 / 外观 / 声音 / 智能 / 角色 / 快捷键。
    /// 每一项仍然直接读写 <see cref="SwaetConfig"/>，改动即时生效并防抖保存。
    /// </summary>
    public partial class SwaetSettingsSidebar : Container
    {
        private readonly SwaetConfig config;
        private readonly Action onClose;
        private readonly Action onEscape;

        private Container panel = null!;
        private Container rail = null!;
        private Container contentHost = null!;
        private Container searchHost = null!;
        private Container searchView = null!;
        private OsuScrollContainer searchScroll = null!;
        private FillFlowContainer searchFlow = null!;
        private SwaetSearchBox searchBox = null!;
        private SwaetIconButton clearSearchButton = null!;
        private OsuSpriteText searchHeading = null!;
        private OsuSpriteText searchSummary = null!;
        private FillFlowContainer categoryFlow = null!;
        private Container header = null!;

        private readonly Dictionary<SwaetSettingsCategory, CategoryButton> categoryButtons = new();
        private readonly Dictionary<SwaetSettingsCategory, CategoryView> views = new();
        private readonly List<SettingEntry> searchIndex = new();
        private readonly List<SettingEntry> currentMatches = new();

        /// <summary>
        /// v0.4 的「段位」两个下拉在 v0.5 换侧边栏时被漏掉了（配置项 RcDan / LnDan 一直还在，
        /// 值也还留着），2026-11-22 用户要求恢复。选项与原版逐字一致。
        /// </summary>
        private static readonly string[] rcDanOptions =
        {
            "未设置", "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10",
            "alpha", "beta", "gamma", "delta", "epsilon",
        };

        private static readonly string[] lnDanOptions =
        {
            "未设置", "1", "2", "3", "4", "5", "6", "7", "8",
            "9", "10", "11", "12", "13", "14", "15", "16",
        };

        private SwaetSettingsCategory selected = SwaetSettingsCategory.Pet;
        private SwaetSettingsCategory buildingCategory;
        private bool searchActive;
        private SwaetTextButton dockLeftButton = null!;
        private SwaetTextButton dockRightButton = null!;
        private OsuSpriteText keyText = null!;
        private double keyRefreshAt;

        public SwaetSettingsSidebar(SwaetConfig config, Action onClose, Action? onEscape = null)
        {
            this.config = config;
            this.onClose = onClose;
            this.onEscape = onEscape ?? onClose;
            RelativeSizeAxes = Axes.None;
            Size = new Vector2(620, 760);
        }

        public override bool HandlePositionalInput => Alpha > 0.01f;

        public override bool HandleNonPositionalInput => Alpha > 0.01f;

        public override bool AcceptsFocus => true;

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (e.Key == osuTK.Input.Key.Escape)
            {
                onEscape();
                return true;
            }

            return base.OnKeyDown(e);
        }

        /// <summary>设置面板打开时先拿住焦点，保证 ESC 不会被背后的游戏界面吃掉。</summary>
        public void FocusForEscape()
        {
            try
            {
                GetContainingFocusManager()?.ChangeFocus(this);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "设置面板聚焦失败（已忽略）");
            }
        }

        /// <summary>
        /// 这些 Form 控件原本只活在 lazer 的 SettingsOverlay 里，会直接解析
        /// <see cref="OverlayColourProvider"/>。我们的二级侧边栏不在原生设置树里，
        /// 所以要在这里补一个粉色主题的 provider，否则 SettingsItemV2 会在加载时抛
        /// DependencyNotRegisteredException。
        /// </summary>
        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.Cache(new OverlayColourProvider(OverlayColourScheme.Pink));
            return dependencies;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            panel = SwaetTheme.Glass(Size, corner: SwaetTheme.Corner, strongBorder: true, shadowRadius: 18);
            panel.RelativeSizeAxes = Axes.Both;
            panel.Size = Vector2.One;

            panel.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(8, 5, 8, 50),
            });

            panel.Add(new SettingsBlocker { RelativeSizeAxes = Axes.Both });

            panel.Add(header = buildHeader());
            panel.Add(rail = buildRail());
            panel.Add(searchHost = buildSearchHost());
            panel.Add(contentHost = new Container
            {
                RelativeSizeAxes = Axes.None,
            });

            buildViews();

            contentHost.Add(searchView = buildSearchView());

            Add(panel);
            SelectCategory(SwaetSettingsCategory.Pet);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            searchBox.Current.BindValueChanged(v => applySearch(v.NewValue), true);
            searchBox.OnCommit += (_, _) =>
            {
                if (currentMatches.Count > 0)
                    jumpTo(currentMatches[0]);
            };
        }

        protected override void Update()
        {
            base.Update();

            if (DrawHeight < 2)
                return;

            header.Height = 56;
            header.Width = 1;

            rail.X = 0;
            rail.Y = 56;
            rail.Width = 156;
            rail.Height = Math.Max(80, DrawHeight - 56);

            searchHost.X = 172;
            searchHost.Y = 56;
            searchHost.Width = Math.Max(120, DrawWidth - 188);
            searchHost.Height = 34;

            contentHost.X = 172;
            contentHost.Y = 98;
            contentHost.Width = Math.Max(120, DrawWidth - 188);
            contentHost.Height = Math.Max(80, DrawHeight - 114);

            if (searchScroll != null)
            {
                searchScroll.Y = 76;
                searchScroll.Height = Math.Max(60, contentHost.Height - 84);
            }

            if (searchSummary != null)
                searchSummary.Width = Math.Max(80, contentHost.Width - 8);

            if (keyText != null && Time.Current >= keyRefreshAt)
            {
                keyRefreshAt = Time.Current + 700;

                try
                {
                    var binding = SwaetPlugin.Instance.Hotkeys?.EffectiveBindings
                        .FirstOrDefault(b => b.GetAction<SwaetAction>() == SwaetAction.ToggleSettings);

                    keyText.Text = binding == null ? "Ctrl+Shift+J" : prettyCombination(binding.KeyCombination);
                }
                catch
                {
                    keyText.Text = "Ctrl+Shift+J";
                }
            }
        }

        // ==================== 框架 ====================

        private Container buildHeader()
        {
            var container = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 56,
            };

            container.Add(new SwaetIconButton(OsuIcon.LeftCircle, onClose, 28)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Position = new Vector2(18, 0),
            });

            var title = new FillFlowContainer
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Position = new Vector2(56, 0),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, -2),
            };

            title.Add(new OsuSpriteText
            {
                Text = "SETTINGS",
                Font = SwaetTheme.Display(17, FontWeight.Bold),
                Colour = SwaetTheme.Text,
            });
            title.Add(SwaetTheme.Label("她的设置", 10f, SwaetTheme.TextFaint));

            container.Add(title);

            container.Add(new SwaetPill("即时保存", SwaetTheme.PinkGhost)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-54, 0),
            });

            container.Add(new Box
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 1,
                Colour = SwaetTheme.Divider,
            });

            return container;
        }

        private Container buildSearchHost()
        {
            var host = new Container
            {
                RelativeSizeAxes = Axes.None,
            };

            searchBox = new SwaetSearchBox
            {
                OnEscape = () => onEscape(),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                RelativeSizeAxes = Axes.X,
                Width = 0.91f,
                Height = 34,
                FontSize = 13,
                PlaceholderText = "搜索设置…（名称 / 关键词）",
                Masking = true,
                CornerRadius = SwaetTheme.ControlCorner,
            };

            host.Add(searchBox);

            clearSearchButton = new SwaetIconButton(OsuIcon.Cross, () => searchBox.Text = "", 24)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Alpha = 0,
            };

            host.Add(clearSearchButton);
            return host;
        }

        private Container buildSearchView()
        {
            var view = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
            };

            searchHeading = SwaetTheme.Label("搜索", 22, SwaetTheme.Text, FontWeight.SemiBold);
            searchHeading.Anchor = Anchor.TopLeft;
            searchHeading.Origin = Anchor.TopLeft;
            searchHeading.Position = new Vector2(0, 0);
            view.Add(searchHeading);

            searchSummary = SwaetTheme.Label("", 11.5f, SwaetTheme.TextMuted, FontWeight.Regular);
            searchSummary.Anchor = Anchor.TopLeft;
            searchSummary.Origin = Anchor.TopLeft;
            searchSummary.Position = new Vector2(1, 33);
            view.Add(searchSummary);

            view.Add(new Box
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 1,
                Position = new Vector2(0, 64),
                Colour = SwaetTheme.Divider,
            });

            searchFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 7),
                Padding = new MarginPadding { Right = 20, Bottom = 24 },
            };

            searchScroll = new OsuScrollContainer
            {
                RelativeSizeAxes = Axes.X,
                ScrollbarVisible = false,
                Child = searchFlow,
            };

            view.Add(searchScroll);
            return view;
        }

        private Container buildRail()
        {
            var container = new Container
            {
                Masking = true,
                CornerRadius = 8,
                Margin = new MarginPadding { Left = 12, Bottom = 12 },
            };

            container.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(5, 3, 6, 30),
            });

            categoryFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Position = new Vector2(8, 10),
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 2),
            };

            addCategory(SwaetSettingsCategory.Pet, "桌宠", OsuIcon.Heart);
            addCategory(SwaetSettingsCategory.Chat, "对话", OsuIcon.Chat);
            addCategory(SwaetSettingsCategory.Appearance, "外观", OsuIcon.Star);
            addCategory(SwaetSettingsCategory.Voice, "声音", OsuIcon.Music);
            addCategory(SwaetSettingsCategory.Ai, "智能", OsuIcon.Graphics);
            addCategory(SwaetSettingsCategory.Character, "角色", OsuIcon.Player);
            addCategory(SwaetSettingsCategory.Hotkeys, "快捷键", OsuIcon.Input);

            container.Add(categoryFlow);

            container.Add(new OsuSpriteText
            {
                Text = "所有改动即时生效",
                Font = SwaetTheme.Chinese(9.5f),
                Colour = SwaetTheme.TextFaint,
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                Y = -10,
            });

            return container;
        }

        private void addCategory(SwaetSettingsCategory category, string text, IconUsage icon)
        {
            var button = new CategoryButton(category, text, icon, () => SelectCategory(category))
            {
                RelativeSizeAxes = Axes.X,
            };

            categoryButtons[category] = button;
            categoryFlow.Add(button);
        }

        private void buildViews()
        {
            views[SwaetSettingsCategory.Pet] = createView(
                SwaetSettingsCategory.Pet,
                "桌宠",
                "她什么时候出现、以什么样子存在。",
                buildPetView);

            views[SwaetSettingsCategory.Chat] = createView(
                SwaetSettingsCategory.Chat,
                "对话",
                "记住多少、什么时候主动开口、能不能看见你。",
                buildChatView);

            views[SwaetSettingsCategory.Appearance] = createView(
                SwaetSettingsCategory.Appearance,
                "外观",
                "立绘与气泡的尺寸、透明度和文字节奏。",
                buildAppearanceView);

            views[SwaetSettingsCategory.Voice] = createView(
                SwaetSettingsCategory.Voice,
                "声音",
                "阿里云 CosyVoice。关掉就只用心声和气泡说话。",
                buildVoiceView);

            views[SwaetSettingsCategory.Ai] = createView(
                SwaetSettingsCategory.Ai,
                "智能",
                "接口、模型、思考强度和联网搜索。",
                buildAiView);

            views[SwaetSettingsCategory.Character] = createView(
                SwaetSettingsCategory.Character,
                "角色",
                "她是谁、和你多亲近，以及直播弹幕。",
                buildCharacterView);

            views[SwaetSettingsCategory.Hotkeys] = createView(
                SwaetSettingsCategory.Hotkeys,
                "快捷键",
                "只保留一个：打开 / 收起这个侧边栏。",
                buildHotkeyView);

            foreach (var v in views.Values)
                contentHost.Add(v);
        }

        private CategoryView createView(SwaetSettingsCategory category, string title, string description, Action<FillFlowContainer> build)
        {
            buildingCategory = category;

            return new CategoryView(title, description, build)
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
            };
        }

        public void SelectCategory(SwaetSettingsCategory category)
        {
            if (searchActive && searchBox != null && !string.IsNullOrEmpty(searchBox.Text))
            {
                searchBox.Text = "";
                applySearch("");
            }

            selected = category;

            foreach (var (cat, button) in categoryButtons)
                button.Selected = cat == category;

            foreach (var (cat, view) in views)
            {
                bool active = cat == category;
                view.Alpha = active ? 1 : 0;
                view.X = active ? 0 : 10000;
            }

            SwaetLog.Log($"设置分类：{CategoryName(category)}");
        }

        private static string CategoryName(SwaetSettingsCategory category) => category switch
        {
            SwaetSettingsCategory.Pet => "桌宠",
            SwaetSettingsCategory.Chat => "对话",
            SwaetSettingsCategory.Appearance => "外观",
            SwaetSettingsCategory.Voice => "声音",
            SwaetSettingsCategory.Ai => "智能",
            SwaetSettingsCategory.Character => "角色",
            _ => "快捷键",
        };

        /// <summary>
        /// <see cref="KeyCombination.ToString"/> 是逗号分隔的枚举数字（例如 1,3,92），
        /// 直接显示会像个 bug；这里按 Ctrl+Shift+J 的习惯顺序排版。
        /// </summary>
        private static string prettyCombination(KeyCombination combination)
        {
            if (combination.Keys.Length == 0)
                return "未绑定";

            return string.Join("+", combination.Keys
                                                 .OrderBy(modifierOrder)
                                                 .Select(prettyKey));
        }

        private static int modifierOrder(InputKey key) => key switch
        {
            InputKey.Control or InputKey.LControl or InputKey.RControl => 0,
            InputKey.Shift or InputKey.LShift or InputKey.RShift => 1,
            InputKey.Alt or InputKey.LAlt or InputKey.RAlt => 2,
            InputKey.Super or InputKey.LSuper or InputKey.RSuper => 3,
            _ => 10,
        };

        private static string prettyKey(InputKey key) => key switch
        {
            InputKey.Control or InputKey.LControl or InputKey.RControl => "Ctrl",
            InputKey.Shift or InputKey.LShift or InputKey.RShift => "Shift",
            InputKey.Alt or InputKey.LAlt or InputKey.RAlt => "Alt",
            InputKey.Super or InputKey.LSuper or InputKey.RSuper => "Win",
            InputKey.Enter => "Enter",
            InputKey.Escape => "Esc",
            InputKey.Space => "Space",
            InputKey.BackSpace => "Backspace",
            InputKey.Delete => "Delete",
            InputKey.Tab => "Tab",
            _ => key.ToString(),
        };

        // ==================== 分类内容 ====================

        private void buildPetView(FillFlowContainer flow)
        {
            section(flow, "存在方式", "最常用的一组开关，先决定她出不出现。");

            add(flow, SwaetSettingsUi.Checkbox("启用桌宠",
                () => config.Enabled, v => config.Enabled = v,
                hint: "关掉则完全隐身，但侧边栏仍可打开",
                keywords: new[] { "enable", "启用", "开关", "隐身" }));

            add(flow, SwaetSettingsUi.Checkbox("立绘常驻（所有界面都显示）",
                () => config.PetAlwaysOn, v => config.PetAlwaysOn = v,
                hint: "关掉则只在打图 / 结算出现",
                keywords: new[] { "常驻", "always", "显示", "主菜单", "选歌" }));

            add(flow, SwaetSettingsUi.Checkbox("只在 osu!mania 出现",
                () => config.OnlyMania, v => config.OnlyMania = v,
                hint: "关掉则其它模式也出现",
                keywords: new[] { "mania", "模式" }));

            add(flow, SwaetSettingsUi.Checkbox("打图时隐藏立绘（只听声音）",
                () => config.HidePetDuringGameplay, v => config.HidePetDuringGameplay = v,
                hint: "她照样会说话 / 念语音",
                keywords: new[] { "隐藏", "挡", "声音" }));

            section(flow, "尺寸与位置", "侧边栏固定占半屏宽、整屏高，只能吸附到屏幕左缘或右缘。");

            add(flow, buildDockRow());

            add(flow, SwaetSettingsUi.Slider("立绘大小",
                () => config.PetScale, v => config.PetScale = v,
                0.10, 1.00, 0.01, hint: "相对屏幕高度的比例", format: "P0",
                keywords: new[] { "大小", "缩放", "size" }));

            add(flow, SwaetSettingsUi.Slider("立绘透明度",
                () => config.PetAlpha, v => config.PetAlpha = v,
                0.20, 1.00, 0.01, format: "P0",
                keywords: new[] { "透明", "alpha" }));

            add(flow, SwaetSettingsUi.Checkbox("水平翻转立绘",
                () => config.PetFlipHorizontal, v => config.PetFlipHorizontal = v,
                hint: "把她放到右边时可以面朝中间",
                keywords: new[] { "翻转", "镜像" }));

            add(flow, SwaetSettingsUi.Checkbox("说话时切换成说话立绘",
                () => config.TalkSprite, v => config.TalkSprite = v,
                keywords: new[] { "立绘", "说话", "talk" }));

            add(flow, SwaetSettingsUi.Button("重置立绘和气泡位置", () =>
            {
                var d = new SwaetConfig();
                config.PetX = d.PetX;
                config.PetY = d.PetY;
                config.BubbleX = d.BubbleX;
                config.BubbleY = d.BubbleY;
                config.BubbleOffsetX = d.BubbleOffsetX;
                config.BubbleOffsetY = d.BubbleOffsetY;
                config.BubbleFollowPet = d.BubbleFollowPet;
                SwaetSettingsUi.Apply();
            }, danger: true, keywords: new[] { "重置", "位置", "reset" }));
        }

        private Container buildDockRow()
        {
            var row = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 78,
                Masking = true,
                CornerRadius = SwaetTheme.CardCorner,
                BorderThickness = 1,
                BorderColour = new Color4(255, 176, 211, 28),
                Margin = new MarginPadding { Bottom = 10 },
            };

            row.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(255, 240, 247, 9),
            });

            var dockTitle = SwaetTheme.Label("侧边栏吸附位置", 12.5f, SwaetTheme.Text, FontWeight.SemiBold);
            dockTitle.Position = new Vector2(14, 10);
            row.Add(dockTitle);

            var dockHint = SwaetTheme.Label("只能贴屏幕左缘或右缘，不能自由拖动。", 10.5f, SwaetTheme.TextFaint, FontWeight.Regular);
            dockHint.Position = new Vector2(14, 34);
            row.Add(dockHint);

            var choices = new FillFlowContainer
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-12, 0),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 0),
            };

            dockLeftButton = new SwaetTextButton("左侧", () => setDock(false), height: 29, minWidth: 58, fontSize: 11.5f);
            dockRightButton = new SwaetTextButton("右侧", () => setDock(true), height: 29, minWidth: 58, fontSize: 11.5f);

            choices.Add(dockLeftButton);
            choices.Add(dockRightButton);
            row.Add(choices);

            SwaetSettingsUi.Register(refreshDockButtons);
            refreshDockButtons();

            addSearchEntry(row, "侧边栏吸附位置", "侧边栏 吸附 左 右 dock");
            return row;
        }

        private void setDock(bool right)
        {
            if (config.SidebarDockedRight == right)
                return;

            config.SidebarDockedRight = right;
            refreshDockButtons();
            SwaetSettingsUi.Apply();
        }

        private void refreshDockButtons()
        {
            if (dockLeftButton == null || dockRightButton == null)
                return;

            dockLeftButton.Accent = !config.SidebarDockedRight;
            dockRightButton.Accent = config.SidebarDockedRight;
        }

        private void buildChatView(FillFlowContainer flow)
        {
            section(flow, "记忆", "她说过的每句话也会留下；对话按成对保留。");

            add(flow, SwaetSettingsUi.Slider("记住多少轮对话",
                () => config.MemoryRounds, v =>
                {
                    config.MemoryRounds = (int)v;
                    SwaetMemory.MaxMessages = Math.Max(0, (int)v) * 2;
                },
                0, 50, 1, hint: "1 轮 = 你一句 + 她一句", format: "0",
                keywords: new[] { "记忆", "轮数", "memory", "历史" }));

            add(flow, SwaetSettingsUi.Button("清空她的短期记忆", () =>
            {
                SwaetPlugin.Instance.Memory?.Forget();
                SwaetPlugin.Instance.Sidebar?.RefreshConversation();
            }, danger: true, keywords: new[] { "清空", "记忆", "forget" }));

            add(flow, SwaetSettingsUi.Button("重新读取账号数据",
                () => SwaetPlugin.Instance.RefreshProfile(allowFetch: true),
                keywords: new[] { "账号", "pp", "排名", "统计" }));

            // ★ 2026-11-22（用户：「可以用言语规范她什么词该说/不该说、什么时候该做什么，永久持续」）
            section(flow, "规矩", "在聊天里说「以后别说『X』」「以后打图别说话」「记住我不吃香菜」——她会自己决定答不答应，答应了就永久记住。");

            add(flow, SwaetSettingsUi.ReadOnly("她记着的规矩",
                () => SwaetRules.StatusLine(),
                keywords: new[] { "规矩", "规则", "rule" }));

            add(flow, SwaetSettingsUi.ReadOnly("规矩清单",
                () => SwaetRules.ListText(),
                keywords: new[] { "规矩", "清单", "列表", "rule" }));

            add(flow, SwaetSettingsUi.Button("清空所有规矩", () =>
            {
                SwaetRules.Clear();
                SwaetPlugin.Instance.PetOverlay?.Say("规矩都清掉了。");
            }, danger: true, keywords: new[] { "规矩", "清空", "取消", "rule" }));

            // ★ 2026-11-22（用户：「可是我需要成长系统」）：
            //   她会自己回头看最近的日子，写成长日记、改喜好和性子；改之前留底，能回滚。
            section(flow, "成长", "她会定期回头看最近的日子，写下来、改自己；每次改动都留底，能回滚。");

            add(flow, SwaetSettingsUi.Checkbox("让她自己成长（定期回顾）",
                () => config.GrowthEnabled, v => config.GrowthEnabled = v,
                hint: "攒够对话才会真的开始，不花多余接口",
                keywords: new[] { "成长", "growth", "日记", "人设" }));

            add(flow, SwaetSettingsUi.Slider("每隔几天梳理一次",
                () => config.GrowthIntervalDays, v => config.GrowthIntervalDays = (int)v,
                1, 30, 1, format: "0",
                hint: "到日子了还要攒够对话才会开始",
                keywords: new[] { "成长", "间隔", "几天", "梳理" }));

            add(flow, SwaetSettingsUi.ReadOnly("她的成长",
                () => SwaetGrowth.StatusLine(),
                keywords: new[] { "成长", "状态", "日记" }));

            add(flow, SwaetSettingsUi.Button("现在梳理一次（会用一次接口）", () =>
            {
                if (!SwaetGrowth.Ready)
                {
                    SwaetPlugin.Instance.PetOverlay?.Say("记忆还没读出来，等会儿再试。");
                    return;
                }

                SwaetPlugin.Instance.PetOverlay?.Say("好，我想想最近的事。");
                _ = SwaetGrowth.ReviewNow(force: true);
            }, keywords: new[] { "成长", "梳理", "现在", "回顾" }));

            add(flow, SwaetSettingsUi.Button("打开成长日记", () =>
            {
                string path = SwaetGrowth.ExportDiary();

                if (path.Length == 0)
                {
                    SwaetPlugin.Instance.PetOverlay?.Say("还没写过日记呢，等攒够了再说。");
                    return;
                }

                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true,
                    });
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "打开成长日记失败");
                    SwaetPlugin.Instance.PetOverlay?.Say("日记写在 " + path);
                }
            }, keywords: new[] { "成长", "日记", "打开", "查看" }));

            add(flow, SwaetSettingsUi.Button("回滚上一次成长", () =>
            {
                bool ok = SwaetGrowth.Rollback();
                SwaetPlugin.Instance.PetOverlay?.Say(ok ? "上次改的已经退回去了。" : "没有可以回滚的改动。");
            }, danger: true, keywords: new[] { "成长", "回滚", "撤销", "还原" }));

            section(flow, "主动开口", "她不是每时每刻都说话；安静地陪着也是陪着。");

            add(flow, SwaetSettingsUi.Checkbox("在选歌界面评价选图和其他人的成绩",
                () => config.CommentOnSongSelect, v => config.CommentOnSongSelect = v,
                keywords: new[] { "选歌", "评价", "排行榜" }));

            add(flow, SwaetSettingsUi.Checkbox("日常闲聊（没在打图时自己找话说）",
                () => config.IdleChatter, v => config.IdleChatter = v,
                keywords: new[] { "闲聊", "日常", "idle" }));

            section(flow, "打图吐槽", "这些是她在游玩过程中开口的时机；全关掉也能只聊天。");

            add(flow, SwaetSettingsUi.Checkbox("静音：打图时完全不吐槽",
                () => config.MuteDuringGameplay, v => config.MuteDuringGameplay = v,
                hint: "聊天不受影响",
                keywords: new[] { "静音", "mute", "打图" }));

            add(flow, SwaetSettingsUi.Checkbox("开局说话",
                () => config.CommentOnStart, v => config.CommentOnStart = v,
                keywords: new[] { "开局", "开始", "start" }));

            add(flow, SwaetSettingsUi.Checkbox("结束时评价（在结算界面说）",
                () => config.CommentOnFinish, v => config.CommentOnFinish = v,
                keywords: new[] { "结算", "结束", "finish" }));

            add(flow, SwaetSettingsUi.Checkbox("断连时吐槽",
                () => config.CommentOnComboBreak, v => config.CommentOnComboBreak = v,
                keywords: new[] { "断连", "combo", "break" }));

            add(flow, SwaetSettingsUi.Checkbox("miss 时吐槽",
                () => config.CommentOnMiss, v => config.CommentOnMiss = v,
                keywords: new[] { "miss", "失误" }));

            add(flow, SwaetSettingsUi.Checkbox("准度掉太多时说话",
                () => config.CommentOnAccDrop, v => config.CommentOnAccDrop = v,
                keywords: new[] { "准度", "acc", "掉" }));

            add(flow, SwaetSettingsUi.Checkbox("血量告急时紧张",
                () => config.CommentOnLowHp, v => config.CommentOnLowHp = v,
                keywords: new[] { "血量", "hp", "低" }));

            add(flow, SwaetSettingsUi.Slider("两条评论最短间隔（秒）",
                () => config.CommentCooldownSeconds, v => config.CommentCooldownSeconds = v,
                0, 120, 1, hint: "0 = 不限制", format: "0",
                keywords: new[] { "间隔", "冷却", "cooldown" }));

            section(flow, "她的感官", "只读游戏状态；不录音、不持续截屏。");

            add(flow, SwaetSettingsUi.Checkbox("感知你在做什么（读前台窗口标题）",
                () => config.SenseForegroundWindow, v => config.SenseForegroundWindow = v,
                hint: "只读标题，不读窗口内容",
                keywords: new[] { "前台", "窗口", "感知" }));

            add(flow, SwaetSettingsUi.Checkbox("实时感官（看见界面 / 听见音乐和判定音）",
                () => config.LiveSenses, v => config.LiveSenses = v,
                keywords: new[] { "实时", "看见", "听见", "感官" }));

            add(flow, SwaetSettingsUi.Checkbox("聊天时允许她看一眼屏幕（截图）",
                () => config.LookInChat, v => config.LookInChat = v,
                hint: "只在你让她看 / 她要求看时截一张",
                keywords: new[] { "截图", "看屏幕", "识图" }));

            add(flow, SwaetSettingsUi.Checkbox("定时读图（截图给能识图的模型看）",
                () => config.ReadScreen, v => config.ReadScreen = v,
                hint: "需要 deepseek-flash 这类支持图片的模型",
                keywords: new[] { "读图", "截图", "识图" }));

            add(flow, SwaetSettingsUi.Slider("读图间隔（秒）",
                () => config.ReadScreenIntervalSeconds, v => config.ReadScreenIntervalSeconds = (int)v,
                0, 600, 10, hint: "0 = 不读", format: "0",
                keywords: new[] { "读图", "间隔" }));
        }

        private void buildAppearanceView(FillFlowContainer flow)
        {
            section(flow, "气泡", "她打图时的吐槽会出现在气泡里；主侧边栏会显示完整对话。");

            add(flow, SwaetSettingsUi.Checkbox("显示气泡",
                () => config.BubbleEnabled, v => config.BubbleEnabled = v,
                keywords: new[] { "气泡", "bubble", "显示" }));

            add(flow, SwaetSettingsUi.Checkbox("气泡跟随立绘",
                () => config.BubbleFollowPet, v => config.BubbleFollowPet = v,
                keywords: new[] { "跟随", "气泡" }));

            add(flow, SwaetSettingsUi.Slider("气泡宽度",
                () => config.BubbleWidth, v => config.BubbleWidth = v,
                0.08, 0.80, 0.01, format: "P0",
                keywords: new[] { "宽度", "气泡" }));

            add(flow, SwaetSettingsUi.Slider("气泡字号",
                () => config.BubbleFontSize, v => config.BubbleFontSize = v,
                12, 40, 1, format: "0",
                keywords: new[] { "字号", "字体", "气泡" }));

            add(flow, SwaetSettingsUi.Slider("气泡透明度",
                () => config.BubbleAlpha, v => config.BubbleAlpha = v,
                0.20, 1.00, 0.01, format: "P0",
                keywords: new[] { "透明", "气泡" }));

            add(flow, SwaetSettingsUi.Checkbox("打字机效果",
                () => config.Typewriter, v => config.Typewriter = v,
                keywords: new[] { "打字机", "typewriter" }));

        }

        private void buildVoiceView(FillFlowContainer flow)
        {
            section(flow, "语音播报", "阿里云百炼的 Qwen TTS，需要单独申请 Key，会产生费用。");

            add(flow, SwaetSettingsUi.Checkbox("启用语音",
                () => config.TtsEnabled, v => config.TtsEnabled = v,
                hint: "关掉就只用文字",
                keywords: new[] { "语音", "tts", "开关" }));

            add(flow, SwaetSettingsUi.TextBox("语音 API Key",
                () => config.TtsApiKey, v => config.TtsApiKey = v,
                hint: "百炼的 Key（和 DeepSeek 不同）",
                placeholder: "sk-...",
                keywords: new[] { "语音", "key", "dashscope" }));

            add(flow, SwaetSettingsUi.Dropdown("音色",
                () => config.TtsVoice, v => config.TtsVoice = v,
                new[] { "longxiaochun_v2", "longxiaoxia_v2", "longyue_v2", "longanhuan" },
                hint: "温柔 / 甜美 / 知性 / 元气",
                keywords: new[] { "音色", "voice", "声音" }));

            add(flow, SwaetSettingsUi.Slider("语音音量",
                () => config.TtsVolume, v => config.TtsVolume = (int)v,
                0, 100, 1, format: "0",
                keywords: new[] { "音量", "volume" }));

            add(flow, SwaetSettingsUi.Slider("语速",
                () => config.TtsRate, v => config.TtsRate = v,
                0.5, 2.0, 0.05, format: "0.00",
                keywords: new[] { "语速", "rate" }));

            // ★ 2026-11-22（用户：「更多一点夹起嗓子的感觉，且更多一点气音」）
            add(flow, SwaetSettingsUi.Slider("音高（往右更「夹」）",
                () => config.TtsPitch, v => config.TtsPitch = v,
                0.85, 1.30, 0.01, format: "0.00",
                hint: "1.08 比原声高约 8%，句子也会短一点",
                keywords: new[] { "音高", "pitch", "夹", "少女" }));

            add(flow, SwaetSettingsUi.Slider("气声",
                () => config.TtsBreath, v => config.TtsBreath = (int)v,
                0, 100, 5, format: "0",
                hint: "她说话时的呼气感；拉到 100 会有点沙",
                keywords: new[] { "气声", "气音", "breath", "呼气" }));

            add(flow, SwaetSettingsUi.TextBox("语气指令（给 TTS 的话）",
                () => config.TtsInstruction, v => config.TtsInstruction = v,
                hint: "留空 = 默认轻声 + 按表情变",
                keywords: new[] { "语气", "指令", "instruction" }));

            add(flow, SwaetSettingsUi.Checkbox("按逗号分段合成（更快，但标点处会断）",
                () => config.TtsSplitByComma, v => config.TtsSplitByComma = v,
                hint: "关着更像人；长句嫌慢再打开",
                keywords: new[] { "分段", "逗号", "split", "停顿" }));

            section(flow, "什么时候念", "语音和气泡是两条独立的通道，可以只留一条。");

            add(flow, SwaetSettingsUi.Checkbox("打图吐槽也念出来",
                () => config.CommentVoice, v => config.CommentVoice = v,
                keywords: new[] { "吐槽", "语音" }));

            add(flow, SwaetSettingsUi.Checkbox("聊天时念出来",
                () => config.ChatVoice, v => config.ChatVoice = v,
                keywords: new[] { "聊天", "语音" }));

            add(flow, SwaetSettingsUi.Button("试听语音",
                () => SwaetPlugin.Instance.PetOverlay?.Tts?.Speak("主人，我是 swaet，能听见吗？"),
                keywords: new[] { "试听", "语音", "test" }));
        }

        private void buildAiView(FillFlowContainer flow)
        {
            section(flow, "接口", "默认 DeepSeek 官方；第三方 OpenAI 兼容接口也能用。");

            add(flow, SwaetSettingsUi.TextBox("API Key",
                () => config.ApiKey, v => config.ApiKey = v,
                hint: "OpenAI 兼容接口的 Key",
                placeholder: "sk-...",
                keywords: new[] { "api", "key", "密钥", "token" }));

            add(flow, SwaetSettingsUi.TextBox("接口地址",
                () => config.ApiBaseUrl, v => config.ApiBaseUrl = v,
                hint: "要 OpenAI 格式的地址",
                keywords: new[] { "url", "地址", "endpoint" }));

            add(flow, SwaetSettingsUi.Dropdown("模型",
                () => config.Model, v => config.Model = v,
                new[] { SwaetModels.Latest, SwaetModels.Pro },
                hint: "deepseek-flash = 最新 V4.1 Flash（推荐）· v4-pro = 最新 V4 Pro（更贵更慢）",
                keywords: new[] { "model", "模型", "flash", "pro" }));

            section(flow, "思考与回复", "思考强度只对 DeepSeek 官方接口生效；关闭时温度才有效。");

            add(flow, SwaetSettingsUi.Dropdown("思考强度（聊天与评价统一）",
                () => config.ThinkingLevel,
                v =>
                {
                    config.ThinkingLevel = v;
                    config.DisableThinking = v == "关闭";
                },
                new[] { "关闭", "自适应", "标准", "深入" },
                hint: "聊天、打图评价、记忆压缩两条路共用这一档；关闭 = 最快，深入 = 更慢更贵",
                keywords: new[] { "思考", "thinking", "reasoning" }));

            add(flow, SwaetSettingsUi.Slider("打图吐槽温度",
                () => config.Temperature, v => config.Temperature = v,
                0, 2, 0.05, hint: "越高越跳脱",
                keywords: new[] { "temperature", "温度", "吐槽" }));

            add(flow, SwaetSettingsUi.Slider("回复长度上限（token）",
                () => config.MaxTokens, v => config.MaxTokens = (int)v,
                100, 1000, 10, hint: "40 字 ≈ 60 token", format: "0",
                keywords: new[] { "token", "长度", "上限" }));

            section(flow, "联网搜索", "默认走 DeepSeek 官方 Search API，复用上面的主 Key。");

            add(flow, SwaetSettingsUi.Checkbox("允许她联网查",
                () => config.WebSearchEnabled, v => config.WebSearchEnabled = v,
                keywords: new[] { "联网", "搜索", "web" }));

            add(flow, SwaetSettingsUi.Checkbox("自动判断该不该查（推荐）",
                () => config.WebSearchAuto, v => config.WebSearchAuto = v,
                keywords: new[] { "自动", "搜索" }));

            add(flow, SwaetSettingsUi.Dropdown("搜索后端",
                () => config.WebSearchProvider, v => config.WebSearchProvider = v,
                new[] { "deepseek", "bing", "duckduckgo", "tavily", "bocha", "serper", "exa", "custom" },
                hint: "deepseek = 官方 Search（复用主 Key）；其它后端按各自规则填 Key",
                keywords: new[] { "搜索", "后端", "tavily", "bocha", "serper", "exa" }));

            add(flow, SwaetSettingsUi.TextBox("搜索接口地址（可选）",
                () => config.WebSearchEndpoint, v => config.WebSearchEndpoint = v,
                hint: "custom 用 {q} 模板；留空用官方地址",
                placeholder: "https://…/{q}",
                keywords: new[] { "搜索", "地址", "endpoint" }));

            add(flow, SwaetSettingsUi.TextBox("搜索 Key（可选）",
                () => config.WebSearchApiKey, v => config.WebSearchApiKey = v,
                hint: "deepseek 留空时自动用主 API Key",
                placeholder: "只填第三方搜索的 Key",
                keywords: new[] { "搜索", "key", "tavily" }));

            add(flow, SwaetSettingsUi.Button("测试接口（让她说一句）",
                () => SwaetPlugin.Instance.Brain?.Comment(new SwaetScene
                {
                    Type = "start", Song = "测试曲目", Stars = 5.5, Mode = "mania", Mods = "4K",
                }, force: true),
                keywords: new[] { "测试", "接口" }));
        }

        private void buildCharacterView(FillFlowContainer flow)
        {
            section(flow, "她是谁", "额外人格设定会追加到系统提示里，不会覆盖基本语气。");

            add(flow, SwaetSettingsUi.TextBox("额外人格设定",
                () => config.ExtraPersona, v => config.ExtraPersona = v,
                hint: "例如「说话带点东北口音」",
                keywords: new[] { "人设", "人格", "persona" }));

            // ★ 2026-11-22（用户：「恢复之前版本的『填水平』系统」）：
            //   v0.5 换侧边栏时把这两个下拉漏掉了，PlayerLevel / 评论敏感度 / 分寸提示一直空着。
            //   选项和文字都照 v0.4.66 的设置面板。
            section(flow, "段位", "她心里有数就行 —— 只用来拿捏跟你说话的分寸。");

            add(flow, SwaetSettingsUi.Dropdown("米段位（reform）",
                () => config.RcDan, v => config.RcDan = v,
                rcDanOptions,
                keywords: new[] { "段位", "dan", "reform", "rc", "米", "水平" }));

            add(flow, SwaetSettingsUi.Dropdown("LN 段位（1-16）",
                () => config.LnDan, v => config.LnDan = v,
                lnDanOptions,
                keywords: new[] { "段位", "dan", "ln", "面条", "水平" }));

            add(flow, SwaetSettingsUi.ReadOnly("当前好感度",
                () => $"{config.Favor} / 1000 · 摸头需要 {SwaetHeadPat.FavorRequired}",
                keywords: new[] { "好感", "favor" }));

            add(flow, SwaetSettingsUi.Slider("好感度成长倍率",
                () => config.FavorMultiplier, v => config.FavorMultiplier = v,
                0.1, 5.0, 0.1, format: "0.0",
                keywords: new[] { "好感", "倍率" }));

            add(flow, SwaetSettingsUi.Button("好感度归零", () =>
            {
                config.Favor = 0;
                SwaetSettingsUi.Apply();
                SwaetSettingsUi.RefreshAll();
            }, danger: true, keywords: new[] { "好感", "归零" }));

            section(flow, "直播弹幕", "开播时她能听到观众在说什么，之后聊天能顺口提到。");

            add(flow, SwaetSettingsUi.Checkbox("把直播间弹幕定期写进短期记忆",
                () => config.LiveChatEnabled, v => config.LiveChatEnabled = v,
                keywords: new[] { "直播", "弹幕", "live" }));

            add(flow, SwaetSettingsUi.TextBox("直播间号（0 = 自动）",
                () => config.LiveRoomId.ToString(),
                v => config.LiveRoomId = int.TryParse(v, out int n) ? Math.Max(0, n) : 0,
                keywords: new[] { "直播间", "room" }));

            add(flow, SwaetSettingsUi.Slider("多久把弹幕汇进记忆（秒）",
                () => config.LiveFlushSeconds, v => config.LiveFlushSeconds = (int)v,
                30, 600, 10, format: "0",
                keywords: new[] { "弹幕", "间隔" }));

            add(flow, SwaetSettingsUi.ReadOnly("直播状态",
                () => SwaetLive.Instance.StatusText(config),
                keywords: new[] { "直播", "状态" }));

            add(flow, SwaetSettingsUi.Button("立刻把攒着的弹幕汇入记忆",
                () => SwaetLive.Instance.FlushNow(SwaetPlugin.Instance.Memory, config),
                keywords: new[] { "弹幕", "汇入", "记忆" }));
        }

        private void buildHotkeyView(FillFlowContainer flow)
        {
            section(flow, "快捷键", "原生设置里只保留一个 swaet 项：打开侧边栏。");

            var box = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 96,
                Masking = true,
                CornerRadius = SwaetTheme.CardCorner,
                BorderThickness = 1,
                BorderColour = SwaetTheme.Border,
                Margin = new MarginPadding { Bottom = 10 },
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(255, 240, 247, 9) },
                    new OsuSpriteText
                    {
                        Text = "打开 / 收起侧边栏",
                        Font = SwaetTheme.Chinese(12.5f, FontWeight.SemiBold),
                        Colour = SwaetTheme.Text,
                        Position = new Vector2(14, 12),
                    },
                    keyText = new OsuSpriteText
                    {
                        Text = "Ctrl+Shift+J",
                        Font = SwaetTheme.Ui(16, FontWeight.Bold),
                        Colour = SwaetTheme.PinkSoft,
                        Position = new Vector2(14, 38),
                    },
                    new OsuSpriteText
                    {
                        Text = "只保留这一个键位；在 osu! 的按键设置里改。",
                        Font = SwaetTheme.Chinese(10.5f),
                        Colour = SwaetTheme.TextFaint,
                        Position = new Vector2(14, 64),
                    },
                },
            };

            flow.Add(box);

            add(flow, SwaetSettingsUi.Button("去 osu! 按键设置修改", () => SwaetPlugin.Instance.OpenNativeInputSettings(),
                keywords: new[] { "按键", "快捷键", "hotkey", "设置" }));

            flow.Add(new OsuSpriteText
            {
                Text = "默认 Ctrl+Shift+J。旧版 Ctrl+Shift+S 会和皮肤编辑器冲突，启动时会自动迁到 J。\n" +
                       "如果不生效，请换一个组合键（避开 C / X / F，它们常被系统或输入法截走）。",
                Font = SwaetTheme.Chinese(10.5f),
                Colour = SwaetTheme.TextFaint,
                RelativeSizeAxes = Axes.X,
                Margin = new MarginPadding { Top = 10, Bottom = 8 },
            });
        }

        // ==================== 小工具 ====================

        private static void section(FillFlowContainer flow, string title, string hint = "")
        {
            var block = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 3),
                Margin = new MarginPadding { Top = 14, Bottom = 3 },
            };

            block.Add(SwaetTheme.Latin(title.ToUpperInvariant(), 9.5f, SwaetTheme.PinkSoft, FontWeight.Bold));

            if (!string.IsNullOrEmpty(hint))
            {
                block.Add(SwaetTheme.Label(hint, 10.5f, SwaetTheme.TextFaint, FontWeight.Regular));
            }

            flow.Add(block);
        }

        private void add(FillFlowContainer flow, Drawable drawable)
        {
            drawable.RelativeSizeAxes = Axes.X;
            flow.Add(drawable);

            // 只有真正的设置项 / 按钮进入搜索索引；小节标题不参与搜索。
            string caption = drawable switch
            {
                SettingsItemV2 item => captionOf(item.Control),
                SettingsButton button => button.Text.ToString(),
                _ => "",
            };

            if (string.IsNullOrWhiteSpace(caption))
                return;

            string terms = drawable switch
            {
                SettingsItemV2 item => string.Join(" ", item.FilterTerms.Select(t => t.ToString())),
                _ => caption,
            };

            addSearchEntry(drawable, caption.Trim(), terms);
        }

        private void addSearchEntry(Drawable row, string caption, string terms)
        {
            string haystack = $"{caption} {terms} {CategoryName(buildingCategory)}".ToLowerInvariant();
            searchIndex.Add(new SettingEntry(row, buildingCategory, caption.Trim(), haystack, searchIndex.Count));
        }

        private static string captionOf(IFormControl control) => control switch
        {
            FormCheckBox checkBox => checkBox.Caption.ToString(),
            FormTextBox textBox => textBox.Caption.ToString(),
            FormSliderBar<double> slider => slider.Caption.ToString(),
            FormDropdown<string> dropdown => dropdown.Caption.ToString(),
            _ => "",
        };

        // ==================== 搜索 ====================

        private void applySearch(string? query)
        {
            if (searchBox == null || views.Count == 0)
                return;

            string text = (query ?? "").Trim();
            bool active = text.Length > 0;
            searchActive = active;

            if (clearSearchButton != null)
                clearSearchButton.Alpha = active ? 1 : 0;

            if (!active)
            {
                searchView.Alpha = 0;
                searchView.X = 10000;

                foreach (var (cat, view) in views)
                {
                    bool show = cat == selected;
                    view.Alpha = show ? 1 : 0;
                    view.X = show ? 0 : 10000;
                }

                currentMatches.Clear();
                return;
            }

            foreach (var view in views.Values)
            {
                view.Alpha = 0;
                view.X = 10000;
            }

            searchView.Alpha = 1;
            searchView.X = 0;

            string[] terms = text.ToLowerInvariant()
                                 .Split(new[] { ' ', '\t', '　' }, StringSplitOptions.RemoveEmptyEntries);

            currentMatches.Clear();
            currentMatches.AddRange(searchIndex.Where(e => terms.All(t => e.Haystack.Contains(t))));

            searchFlow.Clear();
            searchHeading.Text = "搜索";

            if (currentMatches.Count == 0)
            {
                searchSummary.Text = $"没有找到与「{text}」相关的设置。";

                searchFlow.Add(SwaetTheme.Label("换个关键词试试，比如「气泡」「快捷键」「语音」。",
                    12, SwaetTheme.TextFaint));
                return;
            }

            searchSummary.Text = $"找到 {currentMatches.Count} 项设置 · 点击结果直接跳转";

            SwaetSettingsCategory? lastCategory = null;

            foreach (var entry in currentMatches)
            {
                if (lastCategory != entry.Category)
                {
                    lastCategory = entry.Category;
                    searchFlow.Add(new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 21,
                        Margin = new MarginPadding { Top = 8 },
                        Child = SwaetTheme.Latin(CategoryName(entry.Category), 9.5f,
                            SwaetTheme.PinkSoft, FontWeight.Bold),
                    });
                }

                searchFlow.Add(new SearchResultRow(entry.Caption, CategoryName(entry.Category),
                    () => jumpTo(entry)));
            }

            searchScroll.ScrollToStart();
            SwaetLog.Log($"设置搜索：「{text}」→ {currentMatches.Count} 项");
        }

        private void jumpTo(SettingEntry entry)
        {
            SwaetLog.Log($"设置搜索跳转：{CategoryName(entry.Category)} / {entry.Caption}");

            searchBox.Text = "";
            applySearch("");
            SelectCategory(entry.Category);
            UnfocusAll();

            Scheduler.AddDelayed(() =>
            {
                if (views.TryGetValue(entry.Category, out var view))
                    view.ScrollTo(entry.Row);
            }, 120);
        }

        /// <summary>隐藏设置时把焦点也释放，避免按键继续打进看不见的输入框。</summary>
        public void UnfocusAll()
        {
            try
            {
                GetContainingFocusManager()?.ChangeFocus(null);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "取消设置焦点失败（已忽略）");
            }
        }

        private sealed class SettingEntry
        {
            public readonly Drawable Row;
            public readonly SwaetSettingsCategory Category;
            public readonly string Caption;
            public readonly string Haystack;
            public readonly int Order;

            public SettingEntry(Drawable row, SwaetSettingsCategory category, string caption, string haystack, int order)
            {
                Row = row;
                Category = category;
                Caption = caption;
                Haystack = haystack;
                Order = order;
            }
        }

        private partial class SettingsBlocker : Container
        {
            protected override bool OnMouseDown(MouseDownEvent e) => true;

            protected override bool OnScroll(ScrollEvent e) => true;
        }

        private partial class SwaetSearchBox : OsuTextBox
        {
            public Action? OnEscape;

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                if (e.Key == Key.Escape)
                {
                    OnEscape?.Invoke();
                    return true;
                }

                return base.OnKeyDown(e);
            }
        }

        /// <summary>搜索结果行：整行可点，悬停变亮，避免只有一行小字可以点。</summary>
        private partial class SearchResultRow : ClickableContainer
        {
            private readonly Container background;

            public SearchResultRow(string caption, string category, Action action)
            {
                Action = action;
                RelativeSizeAxes = Axes.X;
                Height = 52;
                Masking = true;
                CornerRadius = 12;
                BorderThickness = 1;
                BorderColour = new Color4(255, 176, 211, 26);
                Margin = new MarginPadding { Right = 4 };

                Add(background = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = new Color4(255, 240, 247, 9),
                    },
                });

                Add(new OsuSpriteText
                {
                    Text = caption,
                    Font = SwaetTheme.Chinese(13, FontWeight.SemiBold),
                    Colour = SwaetTheme.Text,
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.TopLeft,
                    Position = new Vector2(14, 8),
                    RelativeSizeAxes = Axes.X,
                    Width = 0.78f,
                });

                Add(new OsuSpriteText
                {
                    Text = category,
                    Font = SwaetTheme.Chinese(9.5f, FontWeight.Regular),
                    Colour = SwaetTheme.TextFaint,
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.TopLeft,
                    Position = new Vector2(14, 29),
                });

                Add(new SpriteText
                {
                    Text = "›",
                    Font = SwaetTheme.Ui(22, FontWeight.SemiBold),
                    Colour = SwaetTheme.PinkSoft,
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Position = new Vector2(-14, 0),
                });
            }

            protected override bool OnHover(HoverEvent e)
            {
                background.FadeColour(SwaetTheme.CardHover, 130, Easing.OutQuint);
                this.ScaleTo(1.008f, 130, Easing.OutQuint);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeColour(Color4.White, 160, Easing.OutQuint);
                this.ScaleTo(1f, 160, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }

        private partial class CategoryButton : ClickableContainer
        {
            private readonly Container background;
            private readonly Box accent;
            private readonly SpriteIcon icon;
            private readonly OsuSpriteText label;
            private bool selected;

            public bool Selected
            {
                get => selected;
                set
                {
                    if (selected == value)
                        return;

                    selected = value;
                    background.FadeColour(selected ? SwaetTheme.PinkGhost : Color4.Transparent, 160, Easing.OutQuint);
                    accent.FadeTo(selected ? 1 : 0, 160, Easing.OutQuint);
                    icon.FadeColour(selected ? SwaetTheme.PinkSoft : SwaetTheme.TextFaint, 160, Easing.OutQuint);
                    label.FadeColour(selected ? SwaetTheme.Text : SwaetTheme.TextMuted, 160, Easing.OutQuint);
                }
            }

            public CategoryButton(SwaetSettingsCategory category, string text, IconUsage iconUsage, Action action)
            {
                Action = action;
                Height = 40;
                Masking = true;
                CornerRadius = SwaetTheme.ControlCorner;

                Add(background = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = SwaetTheme.ControlCorner,
                    Child = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Transparent },
                });

                accent = new Box
                {
                    RelativeSizeAxes = Axes.Y,
                    Width = 2,
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Colour = SwaetTheme.Pink,
                    Alpha = 0,
                };

                Add(accent);

                icon = new SpriteIcon
                {
                    Icon = iconUsage,
                    Size = new Vector2(13),
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Position = new Vector2(12, 0),
                    Colour = SwaetTheme.TextFaint,
                };

                Add(icon);

                label = SwaetTheme.Label(text, 12, SwaetTheme.TextMuted, FontWeight.SemiBold);
                label.Anchor = Anchor.CentreLeft;
                label.Origin = Anchor.CentreLeft;
                label.Position = new Vector2(34, 0);
                Add(label);
            }

            protected override bool OnHover(HoverEvent e)
            {
                if (!selected)
                    background.FadeColour(new Color4(255, 240, 247, 14), 130, Easing.OutQuint);

                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                if (!selected)
                    background.FadeColour(Color4.Transparent, 170, Easing.OutQuint);

                base.OnHoverLost(e);
            }
        }

        private partial class CategoryView : Container
        {
            private readonly OsuScrollContainer scroll;
            private readonly OsuSpriteText description;

            public void ScrollTo(Drawable target)
            {
                try
                {
                    scroll.ScrollIntoView(target, true, 40);
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "设置搜索跳转滚动失败（已忽略）");
                }
            }

            public CategoryView(string title, string descriptionText, Action<FillFlowContainer> build)
            {
                var heading = SwaetTheme.Label(title, 22, SwaetTheme.Text, FontWeight.SemiBold);
                heading.Anchor = Anchor.TopLeft;
                heading.Origin = Anchor.TopLeft;
                heading.Position = new Vector2(0, 0);
                Add(heading);

                description = SwaetTheme.Label(descriptionText, 11.5f, SwaetTheme.TextMuted, FontWeight.Regular);
                description.Anchor = Anchor.TopLeft;
                description.Origin = Anchor.TopLeft;
                description.Position = new Vector2(1, 33);
                Add(description);

                Add(new Box
                {
                    Anchor = Anchor.TopLeft,
                    Origin = Anchor.TopLeft,
                    RelativeSizeAxes = Axes.X,
                    Width = 1,
                    Height = 1,
                    Position = new Vector2(0, 64),
                    Colour = SwaetTheme.Divider,
                });

                var flow = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0, 2),
                    Padding = new MarginPadding { Right = 20, Bottom = 24 },
                };

                build(flow);

                scroll = new OsuScrollContainer
                {
                    RelativeSizeAxes = Axes.X,
                    ScrollbarVisible = false,
                    Child = flow,
                };

                Add(scroll);
            }

            protected override void Update()
            {
                base.Update();

                if (scroll == null)
                    return;

                scroll.Y = 76;
                scroll.Height = Math.Max(60, DrawHeight - 84);
                description.Width = Math.Max(80, DrawWidth - 8);
            }
        }
    }
}
