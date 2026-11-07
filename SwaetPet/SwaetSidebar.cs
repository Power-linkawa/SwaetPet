using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Overlays;
using osu.Framework.Platform;
using osu.Framework.Text;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace SwaetPet
{
    /// <summary>
    /// v0.5 主侧边栏：粉色玻璃、漂浮三角、固定吸附在屏幕左/右半屏。
    ///
    /// 从上到下：标题栏 → 立绘与状态 → 对话记录 → 输入框 → 底栏。
    /// 设置是二级侧边栏，滑入并覆盖主面板（同一块半屏区域），不并排。
    /// 侧边栏打开时自由立绘 / 自由气泡隐藏，两者互斥。
    /// </summary>
    public partial class SwaetSidebar : CompositeDrawable, IHandleGlobalKeyboardInput
    {
        private readonly SwaetConfig config;

        private SwaetTextures textures = null!;
        private Container inputShield = null!;
        private Container panel = null!;
        private Container header = null!;
        private Container hero = null!;
        private Container body = null!;
        private Container composer = null!;
        private Container footer = null!;
        private Container tab = null!;

        private OsuScrollContainer chatScroll = null!;
        private FillFlowContainer chatFlow = null!;
        private Container emptyState = null!;
        private OsuScrollContainer historyScroll = null!;
        private FillFlowContainer historyFlow = null!;
        private Container historyView = null!;
        private bool historyOpen;

        private Sprite petSprite = null!;
        private Container avatar = null!;
        private OsuSpriteText avatarHint = null!;
        private OsuSpriteText greeting = null!;
        private OsuSpriteText statusLine = null!;
        private OsuSpriteText favorText = null!;
        private OsuSpriteText thinkingText = null!;
        private SwaetTextBox input = null!;
        private SwaetTextButton historyButton = null!;
        private SpriteText tabChevron = null!;

        private SwaetSettingsSidebar settingsSidebar = null!;
        private PetOverlay? portraitOverlay;

        // 侧边栏头像的「摸摸头」判定。手感和自由立绘一致，但尺度按 180px 头像换算。
        private const float avatar_head_ratio = 0.35f;
        private const double avatar_stroke_ratio = 0.85;
        private const double avatar_stroke_cooldown = 6000;
        private double avatarStrokeDistance;
        private Vector2? lastAvatarStrokeSample;
        private double lastAvatarPatTime;
        private bool avatarHovered;

        // ESC / 点击面板外部收起。用输入状态轮询，避免依赖某个子控件是否吃了事件。
        private bool lastEscapePressed;
        private bool ignoreEscapeUntilRelease;
        private bool lastLeftPressed;
        private double openedAt;

        [Resolved]
        private SettingsOverlay? nativeSettings { get; set; }

        [Resolved]
        private osu.Framework.Graphics.Rendering.IRenderer renderer { get; set; } = null!;

        public bool IsOpen { get; private set; }
        public bool SettingsOpen { get; private set; }

        public event Action<string>? SwaetSaid;

        private Vector2 panelPosition;
        private Vector2 panelSize;
        private bool layoutDirty = true;
        private double thinkingUntil;
        private bool nativeOpenPending;
        private double lastLayoutWidth;
        private double lastLayoutHeight;
        private bool lastDockRight;
        private Vector2 lastTabTarget = new Vector2(-1, -1);

        private const float tab_width = 26;
        private const float tab_height = 92;

        public SwaetSidebar(SwaetConfig config)
        {
            this.config = config;
            RelativeSizeAxes = Axes.Both;
            Depth = float.MinValue;
        }

        /// <summary>整层参与输入：面板收起时，右缘的 tab 仍要能点。</summary>
        public override bool HandlePositionalInput => true;

        /// <summary>即使焦点落在游戏界面（而不是输入框），也要能收到 ESC。</summary>
        public override bool HandleNonPositionalInput => true;

        /// <summary>侧边栏本身也可以拿焦点；具体文字选择由消息里的选择层处理。</summary>
        public override bool AcceptsFocus => true;

        [BackgroundDependencyLoader]
        private void load()
        {
            textures = new SwaetTextures(renderer);

            InternalChildren = new Drawable[]
            {
                // 展开时整屏吃掉鼠标：面板外不能点/悬停到游戏里的东西，面板内由 PanelBlocker 兜底。
                inputShield = buildInputShield(),
                panel = buildPanel(),
                settingsSidebar = new SwaetSettingsSidebar(config, () => CloseSettings(), Close)
                {
                    Alpha = 0,
                },
                tab = buildTab(),
            };

            // 先只把透明度压到 0，让它照常完成 BDL；真正 Hide() 放到 LoadComplete，
            // 避免 IsPresent=false 的子控件加载被跳过。
            settingsSidebar.Alpha = 0;
            RefreshConversation();

            portraitOverlay = SwaetPlugin.Instance.PetOverlay;

            if (portraitOverlay != null)
            {
                portraitOverlay.PortraitChanged += applyPortrait;
                applyPortrait(portraitOverlay.CurrentTextureName);
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (nativeSettings == null)
                nativeSettings = SwaetPlugin.Instance.SettingsOverlay;

            if (nativeSettings != null)
            {
                nativeSettings.State.BindValueChanged(v =>
                {
                    if (v.NewValue == Visibility.Visible)
                    {
                        // 原生设置一出现，连右缘的收起标签也藏掉，避免和原生设置并排。
                        tab.FadeTo(0, 120, Easing.OutQuint);

                        if (IsOpen || SettingsOpen)
                        {
                            SwaetLog.Log("原生设置打开 → 立刻收起 swaet 侧边栏（两者不能同时存在）");
                            forceClose();
                        }
                    }
                    else
                    {
                        tab.Show();
                        tab.FadeTo(1, 180, Easing.OutQuint);
                    }
                }, true);
            }

            IsOpen = false;
            panel.Alpha = 0;
            panel.Scale = new Vector2(0.985f);
            inputShield.Hide();
            inputShield.Alpha = 0;
            updateLayout(instant: true);
            updateTab(instant: true);
            settingsSidebar.Hide();

            // ⚠️ 透明 ≠ 不参与输入：historyView 是后加的，即使 Alpha=0 也会整个盖住
            //    chatScroll，吃掉消息里的文字选择 / 拖拽。关闭时真正 Hide。
            historyView.Hide();

            if (petSprite != null)
                petSprite.Scale = new Vector2(config.PetFlipHorizontal ? -1f : 1f, 1f);

            if (portraitOverlay == null)
            {
                portraitOverlay = SwaetPlugin.Instance.PetOverlay;

                if (portraitOverlay != null)
                {
                    portraitOverlay.PortraitChanged += applyPortrait;
                    applyPortrait(portraitOverlay.CurrentTextureName);
                }
            }
        }

        protected override void Dispose(bool isDisposing)
        {
            if (isDisposing && portraitOverlay != null)
                portraitOverlay.PortraitChanged -= applyPortrait;

            base.Dispose(isDisposing);
        }

        // ==================== 构建 ====================

        private Container buildInputShield()
        {
            var shield = new InputShield
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
            };

            return shield;
        }

        private Container buildPanel()
        {
            var shell = new Container
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Masking = true,
                // 半屏面板也做成圆角玻璃；外缘贴屏时只切掉 18px，视觉上仍是整屏高。
                CornerRadius = 18,
                CornerExponent = 2.2f,
                BorderThickness = 1,
                BorderColour = SwaetTheme.BorderStrong,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Radius = 26,
                    Colour = new Color4(0, 0, 0, 150),
                    Offset = new Vector2(0, 0),
                },
            };

            shell.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = ColourInfo.GradientVertical(SwaetTheme.PanelTop, SwaetTheme.PanelBottom),
            });

            // 吃掉面板空白处的点击，避免点侧边栏时误触背后的游戏界面。
            shell.Add(new PanelBlocker { RelativeSizeAxes = Axes.Both });

            // 再压一层很薄的暗色，保证亮色曲绘透过玻璃时文字仍然清楚。
            shell.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(8, 4, 8, 44),
            });

            // 右上角的粉色氛围光。
            shell.Add(new Container
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.Centre,
                Size = new Vector2(360),
                Position = new Vector2(50, -30),
                Alpha = 0.10f,
                Child = new Circle
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = SwaetTheme.Pink,
                    Blending = BlendingParameters.Additive,
                },
            });

            shell.Add(new SwaetTriangleField { RelativeSizeAxes = Axes.Both });

            shell.Add(new Box
            {
                RelativeSizeAxes = Axes.X,
                Height = 1,
                Colour = new Color4(255, 195, 224, 70),
            });

            shell.Add(header = buildHeader());
            shell.Add(hero = buildHero());
            shell.Add(body = buildBody());
            shell.Add(composer = buildComposer());
            shell.Add(footer = buildFooter());

            return shell;
        }

        private Container buildHeader()
        {
            var container = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 64,
            };

            container.Add(new PanelBlocker { RelativeSizeAxes = Axes.Both });

            var brand = new FillFlowContainer
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Position = new Vector2(22, 0),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(9, 0),
            };

            brand.Add(new Container
            {
                Size = new Vector2(26),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Children = new Drawable[]
                {
                    new Triangle
                    {
                        Size = new Vector2(19),
                        Colour = SwaetTheme.Pink,
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Rotation = -18,
                        Blending = BlendingParameters.Additive,
                    },
                    new Circle
                    {
                        Size = new Vector2(7),
                        Colour = new Color4(255, 240, 247, 230),
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                    },
                },
            });

            var title = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, -1),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
            };

            title.Add(SwaetTheme.Latin("SWAET", 20, SwaetTheme.Text, FontWeight.Bold));
            title.Add(SwaetTheme.Latin("DESKTOP COMPANION", 7.5f, SwaetTheme.TextFaint, FontWeight.SemiBold));
            brand.Add(title);

            container.Add(brand);

            container.Add(new SwaetPill("v0.5.19")
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Position = new Vector2(170, 0),
            });

            container.Add(new SwaetIconButton(OsuIcon.Cross, Close, 31)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-18, 0),
            });

            container.Add(new Box
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                RelativeSizeAxes = Axes.X,
                Width = 0.90f,
                Height = 1,
                Colour = new Color4(255, 190, 220, 26),
            });

            return container;
        }

        private Container buildHero()
        {
            var container = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 164,
            };

            container.Add(new Container
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.Centre,
                Size = new Vector2(196),
                Position = new Vector2(-58, 78),
                Alpha = 0.55f,
                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 98,
                    BorderThickness = 1,
                    BorderColour = new Color4(255, 144, 194, 45),
                },
            });

            container.Add(new Container
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.Centre,
                Size = new Vector2(250),
                Position = new Vector2(-54, 78),
                Alpha = 0.12f,
                Child = new Circle
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = SwaetTheme.Pink,
                    Blending = BlendingParameters.Additive,
                },
            });

            avatar = new Container
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.Centre,
                Position = new Vector2(-72, 82),
                Size = new Vector2(180),
            };

            petSprite = new Sprite
            {
                Texture = textures.Get("plstand"),
                RelativeSizeAxes = Axes.Both,
                // ⚠️ Sprite 不设 Size 会按纹理原始尺寸（2048）来，RelativeSizeAxes=Both
                //    会把它再乘一次父容器宽度 → 368640px。必须是 1（= 父容器 100%）。
                Size = Vector2.One,
                FillMode = FillMode.Fit,
            };

            avatar.Add(petSprite);

            avatarHint = SwaetTheme.Label("摸摸头", 9.5f, SwaetTheme.TextFaint, FontWeight.Regular);
            avatarHint.Anchor = Anchor.BottomCentre;
            avatarHint.Origin = Anchor.BottomCentre;
            avatarHint.Y = 4;
            avatarHint.Alpha = 0;
            avatar.Add(avatarHint);

            container.Add(avatar);

            var text = new FillFlowContainer
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Position = new Vector2(22, 26),
                Width = 255,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 5),
            };

            greeting = SwaetTheme.Label("晚上好，主人", 25, SwaetTheme.Text, FontWeight.SemiBold);
            text.Add(greeting);

            statusLine = SwaetTheme.Label("我在。想说什么都可以。", 12.5f, SwaetTheme.TextMuted, FontWeight.Regular);
            text.Add(statusLine);

            var chips = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 0),
                Margin = new MarginPadding { Top = 8 },
            };

            chips.Add(new SwaetPill("ONLINE", new Color4(120, 255, 190, 22)));
            chips.Add(new SwaetPill("♡ 好感", SwaetTheme.PinkGhost));
            text.Add(chips);

            container.Add(text);

            favorText = SwaetTheme.Label("", 12, SwaetTheme.TextMuted);
            favorText.Anchor = Anchor.TopLeft;
            favorText.Origin = Anchor.TopLeft;
            favorText.Position = new Vector2(23, 133);
            container.Add(favorText);

            thinkingText = SwaetTheme.Label("她正在想…", 11.5f, SwaetTheme.PinkSoft, FontWeight.SemiBold);
            thinkingText.Anchor = Anchor.TopLeft;
            thinkingText.Origin = Anchor.TopLeft;
            thinkingText.Position = new Vector2(105, 133);
            thinkingText.Alpha = 0;
            container.Add(thinkingText);

            return container;
        }

        private Container buildBody()
        {
            var container = new Container
            {
                RelativeSizeAxes = Axes.X,
                Masking = true,
            };

            chatScroll = new OsuScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                ScrollbarVisible = false,
            };

            chatFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 2),
                Padding = new MarginPadding { Horizontal = 18, Vertical = 8 },
            };

            chatScroll.Add(chatFlow);
            container.Add(chatScroll);

            emptyState = new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Width = 270,
                AutoSizeAxes = Axes.Y,
                Alpha = 0,
                Children = new Drawable[]
                {
                    new SpriteIcon
                    {
                        Icon = OsuIcon.Heart,
                        Size = new Vector2(22),
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Colour = new Color4(255, 128, 184, 130),
                    },
                    new OsuSpriteText
                    {
                        Text = "她在这里，等你先开口。",
                        Font = SwaetTheme.Chinese(12.5f),
                        Colour = SwaetTheme.TextFaint,
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Y = 34,
                    },
                },
            };

            container.Add(emptyState);

            historyView = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                Children = new Drawable[]
                {
                    historyScroll = new OsuScrollContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        ScrollbarVisible = false,
                    },
                },
            };

            historyFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 7),
                Padding = new MarginPadding { Horizontal = 18, Vertical = 10 },
            };

            historyScroll.Add(historyFlow);
            container.Add(historyView);

            return container;
        }

        private Container buildComposer()
        {
            var container = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 96,
                Padding = new MarginPadding { Horizontal = 18, Bottom = 10 },
            };

            var glass = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = 14,
                BorderThickness = 1,
                BorderColour = new Color4(255, 180, 214, 38),
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = new Color4(11, 7, 11, 168),
                    },
                },
            };

            input = new SwaetTextBox
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Position = new Vector2(12, 12),
                Height = 40,
                RelativeSizeAxes = Axes.X,
                Width = 0.78f,
                FontSize = 14,
                PlaceholderText = "和她说点什么…",
                OnSend = send,
                OnEscape = Close,
            };

            glass.Add(input);

            glass.Add(new SwaetTextButton("发送", () => send(input.Text), accent: true, height: 40, minWidth: 74)
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Position = new Vector2(-12, 12),
            });

            glass.Add(new OsuSpriteText
            {
                Text = "Enter 发送  ·  Shift+Enter 换行  ·  她会记住",
                Font = SwaetTheme.Chinese(10.5f),
                Colour = SwaetTheme.TextFaint,
                Anchor = Anchor.BottomLeft,
                Origin = Anchor.BottomLeft,
                Position = new Vector2(14, -9),
            });

            container.Add(glass);
            return container;
        }

        private Container buildFooter()
        {
            var container = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 52,
            };

            container.Add(new Box
            {
                RelativeSizeAxes = Axes.X,
                Height = 1,
                Colour = new Color4(255, 190, 220, 24),
            });

            var left = new FillFlowContainer
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Position = new Vector2(18, 0),
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(7, 0),
            };

            historyButton = new SwaetTextButton("记录", toggleHistory, icon: OsuIcon.Clock, height: 30);
            left.Add(historyButton);

            left.Add(new SwaetTextButton("快捷键", () => OpenSettings(SwaetSettingsCategory.Hotkeys),
                icon: OsuIcon.Input, height: 30));

            container.Add(left);

            container.Add(new SwaetTextButton("设置", () => OpenSettings(SwaetSettingsCategory.Pet),
                accent: true, icon: OsuIcon.Settings, height: 32)
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Position = new Vector2(-18, 0),
            });

            return container;
        }

        private Container buildTab()
        {
            var button = new SidebarTabButton(this)
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopLeft,
                Size = new Vector2(tab_width, tab_height),
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = ColourInfo.GradientVertical(new Color4(55, 22, 42, 245), new Color4(25, 12, 21, 248)),
                    },
                    new Box
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Width = 2,
                        Height = 28,
                        Colour = new Color4(255, 102, 170, 160),
                    },
                    tabChevron = new SpriteText
                    {
                        Text = "‹",
                        Font = SwaetTheme.Ui(28, FontWeight.SemiBold),
                        Colour = SwaetTheme.PinkSoft,
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Y = -2,
                    },
                },
            };

            return button;
        }

        // ==================== 布局 ====================

        protected override void Update()
        {
            base.Update();

            try
            {
                // ⚠️ 侧边栏展开时自由立绘 Alpha=0，PetOverlay.Update 会被框架整个跳过，
                //    延后的表情就永远不落地 → 头像停在旧脸上。这里替它推进表情计时。
                portraitOverlay?.TickPortraitState();

                if (DrawWidth < 2 || DrawHeight < 2)
                    return;

                if (DrawWidth != lastLayoutWidth || DrawHeight != lastLayoutHeight)
                    layoutDirty = true;

                if (config.SidebarDockedRight != lastDockRight)
                    layoutDirty = true;

                if (layoutDirty)
                    updateLayout(instant: !IsOpen);

                updateTab(instant: false);

                bool thinking = thinkingUntil > Time.Current;
                thinkingText.Alpha = thinking ? 1 : 0;

                updateEmptyState();
                updateStatus();

                if (IsOpen && !SettingsOpen)
                    pollAvatarStroke();
                else
                    resetAvatarStroke();

                pollDismissGestures();
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "侧边栏布局更新失败（已忽略）");
            }
        }

        private void updateLayout(bool instant)
        {
            if (DrawWidth < 2 || DrawHeight < 2)
                return;

            lastLayoutWidth = DrawWidth;
            lastLayoutHeight = DrawHeight;

            // 固定半屏宽、整屏高：从屏幕左/右边缘滑入，不允许自由拖动 / 缩放。
            float width = Math.Clamp(DrawWidth * 0.5f, 480, 720);
            float height = DrawHeight;

            panelSize = new Vector2(width, height);
            panelPosition = config.SidebarDockedRight
                ? new Vector2(DrawWidth - width, 0)
                : new Vector2(0, 0);

            panel.Size = panelSize;

            if (instant || !IsOpen)
                panel.Position = panelPosition;
            else
                panel.MoveTo(panelPosition, 230, Easing.OutQuint);

            // ⚠️ 这些容器本身设了 RelativeSizeAxes = Axes.X：
            // 宽度参数是「相对父容器的比例」，不是像素。以前写 header.Width = width(470)，
            // 结果实际宽度 = 470 × 470 = 220900，整块 UI 被撑到屏幕外。
            // 正确写法是 1f（= 父容器 100%）。
            header.Width = 1;
            hero.Width = 1;
            body.Width = 1;
            composer.Width = 1;
            footer.Width = 1;

            hero.Y = 64;
            body.Y = 228;
            footer.Y = height - 52;
            composer.Y = height - 148;
            body.Height = Math.Max(80, height - 228 - 148);

            // 二级设置是覆盖在主面板同一块半屏上的「第二层」，不并排。
            settingsSidebar.Position = panelPosition;
            settingsSidebar.Size = panelSize;

            lastDockRight = config.SidebarDockedRight;
            layoutDirty = false;

            SwaetLog.Log($"侧边栏布局：吸附={(config.SidebarDockedRight ? "右" : "左")} " +
                         $"宽={width:F0} 高={height:F0} 位置=({panelPosition.X:F0},{panelPosition.Y:F0})");
        }

        private void updateTabChevron()
        {
            if (tabChevron == null)
                return;

            // 左吸附：收起时 ›（向右展开），展开时 ‹（向左收起）；右吸附反过来。
            tabChevron.Text = config.SidebarDockedRight
                ? (IsOpen ? "›" : "‹")
                : (IsOpen ? "‹" : "›");
        }

        private void updateTab(bool instant)
        {
            if (tab == null || DrawWidth < 2)
                return;

            // 始终贴屏幕外缘；只随「吸附左 / 右」移动。收起 / 展开不改变它的位置。
            float targetX = config.SidebarDockedRight ? DrawWidth - tab_width : 0;
            float targetY = DrawHeight / 2f - tab_height / 2f;

            var target = new Vector2(targetX, targetY);

            if (instant || (lastTabTarget - target).Length < 0.5f)
            {
                if (instant)
                    tab.Position = target;

                lastTabTarget = target;
                return;
            }

            lastTabTarget = target;
            tab.MoveTo(target, 300, Easing.OutQuint);
        }

        private void updateEmptyState()
        {
            if (emptyState == null || emptyState.Alpha <= 0.001f)
                return;

            emptyState.Y = 0;
        }

        private void updateStatus()
        {            if (greeting == null)
                return;

            int hour = DateTime.Now.Hour;
            greeting.Text = hour switch
            {
                >= 5 and < 11 => "早上好，主人",
                >= 11 and < 14 => "中午好，主人",
                >= 14 and < 18 => "下午好，主人",
                >= 18 and < 23 => "晚上好，主人",
                _ => "这么晚还没睡？",
            };

            var watcher = SwaetPlugin.Instance.Watcher;

            string status = watcher?.InGameplay == true
                ? "你在打图，我看着。"
                : "我在。想说什么都可以。";

            if (statusLine.Text != status)
                statusLine.Text = status;

            string favor = $"好感度 {config.Favor} / 1000";
            if (favorText.Text != favor)
                favorText.Text = favor;
        }

        // ==================== 侧边栏头像：表情 / 摸摸头 ====================

        /// <summary>自由立绘换了表情，侧边栏头像跟着换同一张资源。</summary>
        private void applyPortrait(string textureName)
        {
            if (petSprite == null || textures == null || string.IsNullOrWhiteSpace(textureName))
                return;

            var texture = textures.Get(textureName);

            if (texture != null)
                petSprite.Texture = texture;
        }

        private void setAvatarHover(bool hovered)
        {
            if (avatarHovered == hovered)
                return;

            avatarHovered = hovered;
            avatar.ScaleTo(hovered ? 1.035f : 1f, 180, Easing.OutQuint);
            avatarHint.FadeTo(hovered ? 1 : 0, 160, Easing.OutQuint);
        }

        /// <summary>
        /// 侧边栏里也能摸头：在头像上方 35% 来回蹭够一个头像高度就触发。
        /// 判定和 <see cref="PetOverlay"/> 的自由立绘一致，只是尺度换成头像尺寸。
        /// </summary>
        private void pollAvatarStroke()
        {
            var inputManager = GetContainingInputManager();

            if (inputManager == null || petSprite == null || avatarHint == null)
                return;

            Vector2 cursor = inputManager.CurrentState.Mouse.Position;
            bool overAvatar = petSprite.ReceivePositionalInputAt(cursor);
            setAvatarHover(overAvatar);

            var quad = petSprite.ScreenSpaceDrawQuad;

            if (quad.Width <= 1 || quad.Height <= 1)
            {
                avatarStrokeDistance = 0;
                lastAvatarStrokeSample = cursor;
                return;
            }

            float headTop = quad.TopLeft.Y;
            float headBottom = headTop + quad.Height * avatar_head_ratio;

            bool inHead = cursor.X >= quad.TopLeft.X && cursor.X <= quad.BottomRight.X
                          && cursor.Y >= headTop && cursor.Y <= headBottom;

            if (!inHead)
            {
                lastAvatarStrokeSample = cursor;

                if (avatarStrokeDistance > 0)
                    avatarStrokeDistance = Math.Max(0, avatarStrokeDistance - 700 * Time.Elapsed / 1000.0);

                return;
            }

            if (lastAvatarStrokeSample.HasValue)
            {
                double d = (cursor - lastAvatarStrokeSample.Value).Length;

                // 光标瞬移（切窗口等）不算蹭头
                if (d < Math.Max(32, quad.Height * 0.6))
                    avatarStrokeDistance += d;
            }

            lastAvatarStrokeSample = cursor;

            double threshold = quad.Height * avatar_stroke_ratio;

            if (avatarStrokeDistance < threshold || Time.Current - lastAvatarPatTime <= avatar_stroke_cooldown)
                return;

            avatarStrokeDistance = 0;
            lastAvatarPatTime = Time.Current;

            SwaetLog.Log($"侧边栏头像：蹭头 {threshold:F0}px → 判定摸头");
            SwaetPlugin.Instance.HeadPat();
        }

        private void resetAvatarStroke()
        {
            avatarStrokeDistance = 0;
            lastAvatarStrokeSample = null;

            if (avatarHovered)
            {
                avatarHovered = false;
                avatar.ScaleTo(1f, 160, Easing.OutQuint);
                avatarHint.FadeTo(0, 140, Easing.OutQuint);
            }
        }

        // ==================== 收起手势 ====================

        /// <summary>
        /// ESC 或点击面板 / 收起标签以外的区域 → 收起侧边栏。
        /// 这里直接读输入状态，而不是只依赖 OnMouseDown / OnKeyDown：
        /// 输入框、搜索框、设置里的 Form 控件都可能先把事件吃掉。
        /// </summary>
        private void pollDismissGestures()
        {
            if (!IsOpen && !SettingsOpen)
            {
                lastEscapePressed = false;
                lastLeftPressed = false;
                return;
            }

            var inputManager = GetContainingInputManager();

            if (inputManager == null)
                return;

            bool escapePressed = inputManager.CurrentState.Keyboard.Keys.IsPressed(Key.Escape);

            // 2026-11-07：刚打开时不吃 ESC。osu 的 RawInput 在菜单/设置里按过 Esc 后，
            // 状态可能还是按下（上一次 keyup 在失焦时丢了），侧边栏会「一打开就自己关」。
            // 真机日志：02:26:39 / 02:27:04 两次展开后同一秒出现「ESC → 收起」。
            if (ignoreEscapeUntilRelease)
            {
                // 等这一次（可能是上一次残留的）Esc 真正松开，再开始接受 ESC 收起。
                if (!escapePressed)
                    ignoreEscapeUntilRelease = false;
            }
            else if (escapePressed && !lastEscapePressed && Time.Current >= openedAt + 280)
            {
                SwaetLog.Log("ESC → 收起侧边栏");
                Close();
            }

            lastEscapePressed = escapePressed;

            bool leftPressed = inputManager.CurrentState.Mouse.IsPressed(MouseButton.Left);

            if (leftPressed && !lastLeftPressed && IsOpen && Time.Current >= openedAt + 280)
            {
                Vector2 cursor = inputManager.CurrentState.Mouse.Position;
                bool insidePanel = panel.ReceivePositionalInputAt(cursor);
                bool insideTab = tab.ReceivePositionalInputAt(cursor);

                if (!insidePanel && !insideTab)
                {
                    SwaetLog.Log("点击侧边栏外部 → 收起");
                    Close();
                }
            }

            lastLeftPressed = leftPressed;
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (e.Key == Key.Escape && (IsOpen || SettingsOpen))
            {
                SwaetLog.Log("ESC（全局按键）→ 收起侧边栏");
                Close();
                return true;
            }

            return base.OnKeyDown(e);
        }

        /// <summary>
        /// 点在面板 / 收起标签外面才算「外部点击」。面板空白处有 PanelBlocker 先吃掉，
        /// 所以真正到这里的只有外部区域，不会误伤面板里的控件。
        /// </summary>
        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button != MouseButton.Left || (!IsOpen && !SettingsOpen))
                return false;

            if (panel.ReceivePositionalInputAt(e.ScreenSpaceMousePosition)
                || tab.ReceivePositionalInputAt(e.ScreenSpaceMousePosition))
                return false;

            SwaetLog.Log("点击侧边栏外部（事件）→ 收起");
            Close();
            return true;
        }

        // ==================== 打开 / 关闭 ====================

        public void Toggle()
        {
            if (IsOpen)
                Close();
            else
                Open();
        }

        public void Open()
        {
            if (IsOpen)
                return;

            if (nativeSettings?.State.Value == Visibility.Visible)
            {
                if (!nativeOpenPending)
                {
                    nativeOpenPending = true;
                    nativeSettings.Hide();
                    Scheduler.AddDelayed(() =>
                    {
                        nativeOpenPending = false;

                        if (nativeSettings.State.Value != Visibility.Visible)
                            openNow();
                    }, 260);
                }

                return;
            }

            openNow();
        }

        private void openNow()
        {
            if (IsOpen)
                return;

            IsOpen = true;
            layoutDirty = true;
            openedAt = Time.Current;
            ignoreEscapeUntilRelease = true;

            // 先立起整屏输入盾：展开动画的 380ms 里鼠标也不能漏到游戏界面下面。
            inputShield.Alpha = 1;
            inputShield.Show();
            updateLayout(instant: true);

            if (portraitOverlay != null)
            {
                // 先把已经到点的表情落地，再读当前纹理；否则会拿着一张过期的脸。
                portraitOverlay.TickPortraitState();
                applyPortrait(portraitOverlay.CurrentTextureName);
            }

            // 先放到屏幕外侧，再滑到贴边位置。
            panel.Position = new Vector2(config.SidebarDockedRight ? DrawWidth : -panel.DrawWidth, 0);
            panel.Show();
            panel.Alpha = 0.01f;
            panel.Scale = new Vector2(0.985f);
            panel.MoveToX(panelPosition.X, 380, Easing.OutQuint);
            panel.FadeTo(1, 260, Easing.OutQuint);
            panel.ScaleTo(1, 380, Easing.OutQuint);

            // 侧边栏与自由立绘 / 自由气泡互斥：一打开就收起自由层。
            SwaetPlugin.Instance.PetOverlay?.SetSidebarOpen(true);

            updateTabChevron();
            updateTab(instant: false);

            RefreshConversation();
            Scheduler.AddDelayed(() => input.FocusInput(), 420);

            // 自由气泡的 memory 写入是在 Say 之后异步/紧跟着发生的：
            // 打开 0.8 秒后再同步一次，保证刚在自由模式说的话也出现在历史里。
            Scheduler.AddDelayed(() =>
            {
                if (IsOpen && !historyOpen)
                    RefreshConversation();
            }, 800);

            SwaetLog.Log("侧边栏：展开（自由立绘 / 气泡已收起）");
        }

        public void Close()
        {
            if (!IsOpen && !SettingsOpen)
                return;

            CloseSettings(instant: true);

            IsOpen = false;

            // 面板还要滑出 300ms；这段时间继续挡住鼠标，别让收起的最后一下点到游戏。
            Scheduler.AddDelayed(() =>
            {
                if (!IsOpen)
                {
                    inputShield.Hide();
                    inputShield.Alpha = 0;
                }
            }, 320);

            panel.MoveToX(config.SidebarDockedRight ? DrawWidth + 10 : -panel.DrawWidth - 10, 300, Easing.OutQuint);
            panel.FadeOut(230, Easing.OutQuint);
            updateTabChevron();
            updateTab(instant: false);

            // 等面板完全滑出屏幕后再恢复自由立绘，避免收起动画的 300ms 里两组同现。
            Scheduler.AddDelayed(() =>
            {
                if (!IsOpen)
                    SwaetPlugin.Instance.PetOverlay?.SetSidebarOpen(false);
            }, 310);

            input?.UnfocusInput();
            settingsSidebar?.UnfocusAll();

            // 文字选择层拿过焦点时，关面板要一起放掉；否则 Ctrl+A / Ctrl+C 还会被它截走。
            try
            {
                if (GetContainingInputManager()?.FocusedDrawable is SwaetSelectableText)
                    GetContainingFocusManager()?.ChangeFocus(null);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "关闭侧边栏时释放文字选择焦点失败（已忽略）");
            }

            resetAvatarStroke();
            SwaetLog.Log("侧边栏：收起（自由立绘 / 气泡恢复）");
        }

        private void forceClose()
        {
            IsOpen = false;
            SettingsOpen = false;

            if (settingsSidebar != null)
                settingsSidebar.Hide();

            panel.Alpha = 0;
            inputShield.Hide();
            inputShield.Alpha = 0;
            panel.Position = new Vector2(config.SidebarDockedRight ? DrawWidth + 10 : -panel.DrawWidth - 10, 0);
            SwaetPlugin.Instance.PetOverlay?.SetSidebarOpen(false);
            updateTabChevron();
            updateTab(instant: true);
            input?.UnfocusInput();
        }

        // ==================== 设置 ====================

        public void OpenSettings(SwaetSettingsCategory category = SwaetSettingsCategory.Pet)
        {
            if (nativeSettings?.State.Value == Visibility.Visible)
            {
                nativeSettings.Hide();
                Scheduler.AddDelayed(() => OpenSettings(category), 260);
                return;
            }

            if (!IsOpen)
                Open();

            if (!IsOpen)
                return;

            layoutDirty = true;
            updateLayout(instant: true);

            settingsSidebar.SelectCategory(category);
            SwaetSettingsUi.RefreshAll();

            float targetX = panelPosition.X;

            if (!SettingsOpen)
            {
                SettingsOpen = true;
                settingsSidebar.Show();
                settingsSidebar.Alpha = 0;
                settingsSidebar.X = targetX + (config.SidebarDockedRight ? -40 : 40);
                settingsSidebar.MoveToX(targetX, 340, Easing.OutQuint);
                settingsSidebar.FadeTo(1, 260, Easing.OutQuint);
                Scheduler.AddDelayed(() => settingsSidebar.FocusForEscape(), 360);

                // 二级设置覆盖主面板；主面板只作为背后的底色，不能和自由气泡/立绘同现。
                panel.FadeTo(0.35f, 240, Easing.OutQuint);
                SwaetLog.Log($"侧边栏：设置展开（{category}，覆盖主面板）");
            }
            else
            {
                settingsSidebar.Show();
                settingsSidebar.Alpha = 1;
                settingsSidebar.X = targetX;
            }
        }

        public void CloseSettings(bool instant = false)
        {
            if (!SettingsOpen)
                return;

            SettingsOpen = false;
            panel.FadeTo(1f, 220, Easing.OutQuint);
            settingsSidebar.UnfocusAll();

            if (instant)
            {
                settingsSidebar.Hide();
            }
            else
            {
                float targetX = panelPosition.X + (config.SidebarDockedRight ? -40 : 40);
                settingsSidebar.MoveToX(targetX, 220, Easing.OutQuint);
                settingsSidebar.FadeOut(180, Easing.OutQuint);
                Scheduler.AddDelayed(() => settingsSidebar.Hide(), 220);
            }

            SwaetLog.Log("侧边栏：设置收起");
        }

        // ==================== 对话 ====================

        /// <summary>设置里改了吸附方向后，重新排版并让面板滑到新的边缘。</summary>
        public void ApplyConfig()
        {
            layoutDirty = true;

            if (DrawWidth > 1 && DrawHeight > 1)
                updateLayout(instant: false);

            if (petSprite != null)
                petSprite.Scale = new Vector2(config.PetFlipHorizontal ? -1f : 1f, 1f);

            updateTabChevron();
            updateTab(instant: false);
        }

        public void RefreshConversation()
        {
            if (chatFlow == null)
                return;

            chatFlow.Clear();

            var memory = SwaetPlugin.Instance.Memory;

            // 2026-11-07：显示用 Transcript，不用给接口的 History。
            // History 会被权重裁剪 / 压缩 / 清数据，重启后侧边栏就会少一截；Transcript 不参与请求，
            // 上限更宽，专门保证「重启后刚才说过的话还在」。
            var transcript = memory?.Transcript;
            var history = transcript is { Count: > 0 } ? transcript : memory?.History;

            if (history == null || history.Count == 0)
            {
                emptyState.FadeTo(1, 220, Easing.OutQuint);
                return;
            }

            emptyState.FadeTo(0, 160, Easing.OutQuint);

            bool added = false;

            // 打图场面记录（user + scene）是给 AI 看的上下文，不塞进聊天；
            // 但**她说过的每一句气泡**（assistant + scene）要进历史 —— 这样自由气泡和侧边栏同步。
            foreach (var m in history.Skip(Math.Max(0, history.Count - 160))
                                     .Where(m => !(m.IsUser && m.IsScene)))
            {
                addMessage(m.Content, m.IsUser, m.IsScene);
                added = true;
            }

            if (!added)
                emptyState.FadeTo(1, 220, Easing.OutQuint);

            Scheduler.AddDelayed(() => chatScroll?.ScrollToEnd(), 60);
        }

        public void OnSwaetSaid(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            Scheduler.Add(() =>
            {
                if (!IsOpen)
                    return;

                if (historyOpen)
                    toggleHistory();

                addMessage(text, false, false);
                clearThinking();
                Scheduler.AddDelayed(RefreshHistoryIfOpen, 120);
            });

            SwaetSaid?.Invoke(text);
        }

        private void RefreshHistoryIfOpen()
        {
            if (historyOpen)
                buildHistory();
        }

        private void addMessage(string text, bool user, bool scene)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            float maxWidth = Math.Max(180, (chatScroll.DrawWidth > 2 ? chatScroll.DrawWidth : body.DrawWidth) - 54);
            float estimated = 34;

            foreach (char c in text)
                estimated += c < 128 ? 7.8f : 14.2f;

            float width = Math.Min(maxWidth, Math.Max(110, estimated));

            var bubble = new SwaetChatBubble(text, user, scene, width);
            var row = new SwaetChatRow(bubble, user);

            chatFlow.Add(row);
            emptyState.FadeTo(0, 120, Easing.OutQuint);

            // 显示上限只防极端长会话卡顿；不要再用 34 条把「重启前的消息」切掉。
            while (chatFlow.Children.Count > 180)
            {
                var oldest = chatFlow.Children[0];
                chatFlow.Remove(oldest, true);
            }

            Scheduler.AddDelayed(() => chatScroll?.ScrollToEnd(), 40);
        }

        private void send(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            string message = text.Trim();
            input.Text = "";
            addMessage(message, true, false);
            setThinking();

            try
            {
                SwaetPlugin.Instance.Brain?.Chat(message);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "侧边栏发送对话失败（已忽略）");
                clearThinking();
            }
        }

        private void setThinking()
        {
            thinkingUntil = Time.Current + 45_000;
        }

        private void clearThinking()
        {
            thinkingUntil = 0;
        }

        /// <summary>把光标送回输入框（点她本人、或从设置回来时用）。</summary>
        public void FocusInput()
        {
            if (!IsOpen)
                return;

            input.FocusInput();
        }

        /// <summary>进入游玩前必须调用：输入框有焦点会把打图按键全变成打字。</summary>
        public void Unfocus() => input?.UnfocusInput();

        private void toggleHistory()
        {
            historyOpen = !historyOpen;

            if (historyOpen)
            {
                buildHistory();
                historyView.Show();
                historyView.FadeTo(1, 180, Easing.OutQuint);
                chatScroll.FadeTo(0, 160, Easing.OutQuint);
                historyButton.Text = "返回";
                Scheduler.AddDelayed(() => historyScroll?.ScrollToEnd(), 60);
            }
            else
            {
                historyView.FadeTo(0, 160, Easing.OutQuint);
                chatScroll.FadeTo(1, 180, Easing.OutQuint);
                historyButton.Text = "记录";
                Scheduler.AddDelayed(() =>
                {
                    if (!historyOpen)
                        historyView.Hide();
                }, 180);
            }
        }

        private void buildHistory()
        {
            historyFlow.Clear();

            var memory = SwaetPlugin.Instance.Memory;
            var transcript = memory?.Transcript;
            var history = transcript is { Count: > 0 } ? transcript : memory?.History;

            if (history == null || history.Count == 0)
            {
                historyFlow.Add(SwaetTheme.Label("还没有说过话。", 12, SwaetTheme.TextFaint));
                return;
            }

            foreach (var m in history.Skip(Math.Max(0, history.Count - 200)))
            {
                string who = m.IsUser ? "你" : "她";
                Color4 colour = m.IsUser ? new Color4(255, 172, 208, 255) : SwaetTheme.TextMuted;

                historyFlow.Add(new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0, 2),
                    Children = new Drawable[]
                    {
                        new OsuSpriteText
                        {
                            Text = $"{who}  ·  {SwaetMemory.RelativeLabel(m)}",
                            Font = SwaetTheme.Chinese(10.5f, FontWeight.SemiBold),
                            Colour = m.IsUser ? SwaetTheme.PinkSoft : SwaetTheme.TextFaint,
                        },
                        new TextFlowContainer(t => t.Font = SwaetTheme.Chinese(12.5f))
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Text = m.Content,
                            Colour = colour,
                        },
                    },
                });
            }
        }

        // ==================== 内部控件 ====================

        /// <summary>
        /// 展开侧边栏时铺满整屏的输入盾。
        ///
        /// 2026-11-07 用户反馈：鼠标移到展开的侧边栏上时，下面（游戏界面 / 成绩面板）还会被选中。
        /// 光靠面板里的 <see cref="PanelBlocker"/> 不够 —— 面板外、动画中的缝隙、以及 hover 事件
        /// 都可能漏下去。这里用一个整屏、在最底层的透明容器把所有位置输入吃掉；
        /// 面板 / 设置 / tab 都排在它后面，所以面板里的控件仍能正常点。
        /// </summary>
        private partial class InputShield : Container
        {
            public InputShield()
            {
                RelativeSizeAxes = Axes.Both;
            }

            public override bool HandlePositionalInput => true;

            protected override bool OnMouseDown(MouseDownEvent e) => true;

            protected override void OnMouseUp(MouseUpEvent e)
            {
            }

            // ⚠️ 不要吃掉 OnMouseMove：osu! 的 MenuCursorContainer 靠 MouseInputDetector
            // 收到 MouseMove 才把「最后输入是鼠标」置真。整屏输入盾把 MouseMove 吃掉后，
            // 用户打字 / 按 ESC 再移动鼠标，光标会一直隐藏
            // （真机 2026-11-07：打开侧边栏后鼠标莫名其妙不见）。点击 / 滚轮 / 拖拽照挡。
            protected override bool OnHover(HoverEvent e) => true;

            protected override void OnHoverLost(HoverLostEvent e)
            {
                base.OnHoverLost(e);
            }

            protected override bool OnScroll(ScrollEvent e) => true;

            protected override bool OnDragStart(DragStartEvent e) => true;

            protected override void OnDrag(DragEvent e)
            {
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
            }

            protected override bool OnClick(ClickEvent e) => true;

            protected override bool OnDoubleClick(DoubleClickEvent e) => true;
        }

        private partial class PanelBlocker : Container
        {
            protected override bool OnMouseDown(MouseDownEvent e) => true;

            protected override void OnMouseUp(MouseUpEvent e)
            {
            }

            // 同上：面板也要放过 MouseMove，否则鼠标停在面板上时 MenuCursor 收不到移动。
            protected override bool OnHover(HoverEvent e) => true;

            protected override bool OnScroll(ScrollEvent e) => true;

            protected override bool OnDragStart(DragStartEvent e) => true;

            protected override bool OnClick(ClickEvent e) => true;

            protected override bool OnDoubleClick(DoubleClickEvent e) => true;
        }

        private partial class SidebarTabButton : ClickableContainer
        {
            private readonly SwaetSidebar owner;

            public SidebarTabButton(SwaetSidebar owner)
            {
                this.owner = owner;
                Action = owner.Toggle;
                Masking = true;
                // 贴屏幕边，不能留圆角缝；内缘用粉色竖线做提示。
                CornerRadius = 0;
                BorderThickness = 1;
                BorderColour = SwaetTheme.BorderStrong;
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Radius = 18,
                    Colour = new Color4(0, 0, 0, 120),
                };
            }

            protected override bool OnHover(HoverEvent e)
            {
                this.ScaleTo(1.06f, 160, Easing.OutQuint);
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                this.ScaleTo(1f, 200, Easing.OutQuint);
                base.OnHoverLost(e);
            }
        }

        private partial class SwaetTextBox : OsuTextBox
        {
            public Action<string>? OnSend { get; set; }
            public Action? OnEscape { get; set; }

            public SwaetTextBox()
            {
                Masking = true;
                CornerRadius = 9;
            }

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                if (e.Key == Key.Escape)
                {
                    OnEscape?.Invoke();
                    return true;
                }

                return base.OnKeyDown(e);
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                OnCommit += (_, _) => OnSend?.Invoke(Text);
            }

            public void FocusInput()
            {
                try
                {
                    GetContainingFocusManager()?.ChangeFocus(this);
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "侧边栏输入框聚焦失败（已忽略）");
                }
            }

            public void UnfocusInput()
            {
                try
                {
                    if (HasFocus)
                        GetContainingFocusManager()?.ChangeFocus(null);
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "侧边栏输入框取消焦点失败（已忽略）");
                }
            }
        }

        private partial class SwaetChatRow : CompositeDrawable
        {
            private readonly Drawable bubble;
            private readonly bool user;

            public SwaetChatRow(Drawable bubble, bool user)
            {
                this.bubble = bubble;
                this.user = user;
                RelativeSizeAxes = Axes.X;
                AddInternal(bubble);
            }

            protected override void Update()
            {
                base.Update();

                Height = bubble.DrawHeight + 8;
                bubble.X = user ? Math.Max(0, DrawWidth - bubble.DrawWidth) : 0;
            }
        }

        private partial class SwaetChatBubble : Container
        {
            public SwaetChatBubble(string text, bool user, bool scene, float width)
            {
                Width = width;
                AutoSizeAxes = Axes.Y;
                Masking = true;
                CornerRadius = 13;
                CornerExponent = 2.2f;
                BorderThickness = 1;

                // ★ 2026-11-07：自动弹出的话不再用半透明 / 灰色标记。
                //   用户要的是「她说的就是她说的」——侧边栏里和正常对话同一条样式，
                //   只在记忆里保留 kind=scene（给上下文和裁剪用），显示层不区分。
                BorderColour = user ? new Color4(255, 150, 197, 58) : new Color4(255, 196, 222, 30);

                Color4 surface = user ? SwaetTheme.UserBubble : SwaetTheme.SwaetBubble;
                Color4 textColour = SwaetTheme.Text;

                Add(new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = surface,
                });

                if (!user)
                {
                    Add(new Box
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = 2,
                        Colour = SwaetTheme.Pink,
                        Alpha = 0.65f,
                    });
                }

                int leftPadding = user ? 14 : 18;

                var content = new FillFlowContainer
                {
                    Width = width,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding { Vertical = 9, Left = leftPadding, Right = 16 },
                    Spacing = new Vector2(0, 3),
                };

                // 自动评论也是她说的话：不额外挂「打图」/「场面」的专属标记。
                string name = user ? "你" : "swaet";

                content.Add(new OsuSpriteText
                {
                    Text = name,
                    Font = SwaetTheme.Ui(8.5f, FontWeight.Bold),
                    Colour = user ? SwaetTheme.PinkSoft : SwaetTheme.TextFaint,
                });

                content.Add(new SwaetSelectableText(
                    text,
                    Math.Max(60, width - leftPadding - 16),
                    SwaetTheme.Chinese(13.5f, FontWeight.Regular),
                    textColour));

                Add(content);
            }
        }

        /// <summary>
        /// 真正的文字选择层：按住左键划过哪几个字就选哪几个字，Ctrl+C 复制选中片段。
        /// 不再提供「复制整条」按钮，也不再把整颗气泡当成一个选择单位。
        /// </summary>
        private partial class SwaetSelectableText : CompositeDrawable
        {
            private const float line_height_ratio = 1.35f;

            private readonly string rawText;
            private readonly FillFlowContainer lines;
            private readonly List<SwaetTextLineRow> rows = new();

            private TextPoint selectionStart;
            private TextPoint selectionEnd;
            private bool dragging;
            private bool selectionDirty;

            [Resolved]
            private Clipboard? clipboard { get; set; }

            public override bool AcceptsFocus => true;

            public SwaetSelectableText(string text, float width, FontUsage font, Color4 colour)
            {
                rawText = text;
                float fontSize = font.Size;
                float lineHeight = fontSize * line_height_ratio;

                Width = width;
                AutoSizeAxes = Axes.Y;

                AddInternal(lines = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                });

                foreach (var wrapped in wrapText(text, width, fontSize))
                {
                    var chars = wrapped.Characters;
                    var lineChars = new char[chars.Count];
                    var originalIndices = new int[chars.Count];

                    for (int i = 0; i < chars.Count; i++)
                    {
                        lineChars[i] = chars[i].Character;
                        originalIndices[i] = chars[i].OriginalIndex;
                    }

                    var row = new SwaetTextLineRow(
                        new string(lineChars),
                        originalIndices,
                        wrapped.StartOriginal,
                        width,
                        font,
                        lineHeight,
                        colour);

                    rows.Add(row);
                    lines.Add(row);
                }
            }

            protected override void Update()
            {
                base.Update();

                if (selectionDirty)
                {
                    selectionDirty = false;
                    applySelection();
                }
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (e.Button != MouseButton.Left)
                    return false;

                dragging = true;
                selectionStart = selectionEnd = pointAt(e.ScreenSpaceMousePosition);
                selectionDirty = true;

                try
                {
                    GetContainingFocusManager()?.ChangeFocus(this);
                }
                catch (Exception ex)
                {
                    SwaetLog.Warn(ex, "聚焦文字选择层失败（已忽略）");
                }

                return true;
            }

            protected override bool OnDragStart(DragStartEvent e) => dragging;

            protected override void OnDrag(DragEvent e)
            {
                if (!dragging)
                    return;

                selectionEnd = pointAt(e.ScreenSpaceMousePosition);
                selectionDirty = true;
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                dragging = false;
                base.OnDragEnd(e);
            }

            protected override void OnMouseUp(MouseUpEvent e)
            {
                if (e.Button != MouseButton.Left)
                    return;

                dragging = false;
            }

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                bool ctrl = e.IsPressed(Key.LControl) || e.IsPressed(Key.RControl);

                if (ctrl && e.Key == Key.C)
                    return copySelection();

                if (ctrl && e.Key == Key.A)
                {
                    selectAll();
                    return true;
                }

                return base.OnKeyDown(e);
            }

            private bool copySelection()
            {
                var (start, end) = orderedSelection();

                if (start.Line == end.Line && start.Char == end.Char)
                    return false;

                int from = originalIndexAt(start);
                int to = originalIndexAt(end);

                if (to <= from)
                    return false;

                string selected = rawText.Substring(from, to - from);

                if (selected.Length == 0)
                    return false;

                try
                {
                    if (clipboard == null)
                    {
                        SwaetLog.Warn("复制选中对话失败：拿不到系统剪贴板");
                        return false;
                    }

                    clipboard.SetText(selected);
                    SwaetLog.Log($"已复制选中的对话（{selected.Length} 字）");
                    return true;
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "复制选中对话失败（已忽略）");
                    return false;
                }
            }

            private void selectAll()
            {
                if (rows.Count == 0)
                    return;

                selectionStart = new TextPoint(0, 0);
                selectionEnd = new TextPoint(rows.Count - 1, rows[^1].OriginalIndices.Length);
                selectionDirty = true;
            }

            private void applySelection()
            {
                var (start, end) = orderedSelection();

                for (int i = 0; i < rows.Count; i++)
                {
                    int from = 0;
                    int to = 0;

                    if (i >= start.Line && i <= end.Line)
                    {
                        from = i == start.Line ? start.Char : 0;
                        to = i == end.Line ? end.Char : rows[i].OriginalIndices.Length;
                    }

                    rows[i].SetSelection(from, to);
                }
            }

            private (TextPoint start, TextPoint end) orderedSelection()
            {
                if (selectionStart.Line < selectionEnd.Line
                    || (selectionStart.Line == selectionEnd.Line && selectionStart.Char <= selectionEnd.Char))
                    return (selectionStart, selectionEnd);

                return (selectionEnd, selectionStart);
            }

            private int originalIndexAt(TextPoint point)
            {
                if (rows.Count == 0)
                    return 0;

                var row = rows[Math.Clamp(point.Line, 0, rows.Count - 1)];

                if (row.OriginalIndices.Length == 0)
                    return row.StartOriginal;

                if (point.Char < row.OriginalIndices.Length)
                    return row.OriginalIndices[Math.Max(0, point.Char)];

                return row.OriginalIndices[^1] + 1;
            }

            private TextPoint pointAt(Vector2 screenSpacePosition)
            {
                if (rows.Count == 0)
                    return default;

                Vector2 local = ToLocalSpace(screenSpacePosition);

                int closest = 0;
                float closestDistance = float.MaxValue;

                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    float centerY = row.DrawPosition.Y + row.DrawHeight / 2;
                    float distance = Math.Abs(local.Y - centerY);

                    if (distance < closestDistance)
                    {
                        closestDistance = distance;
                        closest = i;
                    }
                }

                var target = rows[closest];
                float localX = local.X - target.DrawPosition.X;

                return new TextPoint(closest, target.IndexAt(localX));
            }

            /// <summary>
            /// 按显示宽度硬换行，同时把每个字符记回原文下标。
            /// 自动换行只插 '\n'、不删字，所以复制时能按原文下标切出干净的一段。
            /// </summary>
            private static List<WrappedLine> wrapText(string text, float width, float fontSize)
            {
                var result = new List<WrappedLine>
                {
                    new WrappedLine { StartOriginal = 0 },
                };

                float used = 0;
                float limit = Math.Max(40, width);

                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];

                    if (c == '\n')
                    {
                        result.Add(new WrappedLine
                        {
                            StartOriginal = i + 1,
                            HardBreak = true,
                        });
                        used = 0;
                        continue;
                    }

                    float charWidth = c < 128 ? fontSize * 0.58f : fontSize * 1.05f;

                    if (used > 0 && used + charWidth > limit)
                    {
                        result.Add(new WrappedLine { StartOriginal = i });
                        used = 0;
                    }

                    result[^1].Characters.Add(new WrappedCharacter(c, i));
                    used += charWidth;
                }

                // 避免最后一行只剩「习 / 事？」这种孤儿字：从上一行借一个字符下来。
                // 只借自动换行产生的行，不跨显式换行搬字。
                for (int i = 1; i < result.Count; i++)
                {
                    var current = result[i];
                    var previous = result[i - 1];

                    if (current.HardBreak || current.Characters.Count == 0
                        || current.Characters.Count > 2 || previous.Characters.Count <= 4)
                        continue;

                    var moved = previous.Characters[^1];
                    previous.Characters.RemoveAt(previous.Characters.Count - 1);
                    current.Characters.Insert(0, moved);
                    current.StartOriginal = moved.OriginalIndex;
                }

                return result;
            }

            private readonly struct WrappedCharacter
            {
                public readonly char Character;
                public readonly int OriginalIndex;

                public WrappedCharacter(char character, int originalIndex)
                {
                    Character = character;
                    OriginalIndex = originalIndex;
                }
            }

            private sealed class WrappedLine
            {
                public readonly List<WrappedCharacter> Characters = new();
                public int StartOriginal;
                public bool HardBreak;
            }

            private readonly struct TextPoint
            {
                public readonly int Line;
                public readonly int Char;

                public TextPoint(int line, int character)
                {
                    Line = line;
                    Char = character;
                }
            }
        }

        private partial class SwaetTextLineRow : CompositeDrawable
        {
            private static readonly Color4 selection_colour = new Color4(255, 118, 178, 86);

            private readonly SwaetLineText text;
            private readonly Container highlights;
            private readonly float lineHeight;

            public readonly int[] OriginalIndices;
            public readonly int StartOriginal;

            public SwaetTextLineRow(string lineText, int[] originalIndices, int startOriginal, float width, FontUsage font, float lineHeight, Color4 colour)
            {
                OriginalIndices = originalIndices;
                StartOriginal = startOriginal;
                this.lineHeight = lineHeight;

                Width = width;
                Height = lineHeight;

                AddInternal(highlights = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                });

                AddInternal(text = new SwaetLineText
                {
                    Text = lineText,
                    Font = font,
                    Colour = colour,
                    Width = width,
                    AllowMultiline = false,
                });
            }

            public int Length => OriginalIndices.Length;

            public float CaretX(int index) => text.CaretX(index);

            public int IndexAt(float x) => text.IndexAt(x);

            public void SetSelection(int start, int end)
            {
                highlights.Clear();

                start = Math.Clamp(start, 0, Length);
                end = Math.Clamp(end, 0, Length);

                if (end <= start)
                    return;

                float left = text.CaretX(start);
                float right = text.CaretX(end);

                if (right <= left)
                    right = left + 2;

                highlights.Add(new Box
                {
                    Position = new Vector2(left, 0),
                    Size = new Vector2(right - left, lineHeight),
                    Colour = selection_colour,
                });
            }
        }

        /// <summary>
        /// 只是 SpriteText，但把内部 TextBuilder 的字符布局暴露出来，用于按字符命中 / 画选择高亮。
        /// </summary>
        private partial class SwaetLineText : SpriteText
        {
            private TextBuilder? builder;

            public IReadOnlyList<TextBuilderGlyph> Glyphs
            {
                get
                {
                    // 访问 Height 会触发 SpriteText 内部排版，builder 此时已由 CreateTextBuilder 赋值。
                    _ = Height;
                    return builder?.Characters ?? (IReadOnlyList<TextBuilderGlyph>)Array.Empty<TextBuilderGlyph>();
                }
            }

            protected override TextBuilder CreateTextBuilder(ITexturedGlyphLookupStore store)
            {
                builder = base.CreateTextBuilder(store);
                return builder;
            }

            public float CaretX(int index)
            {
                var glyphs = Glyphs;

                if (index <= 0 || glyphs.Count == 0)
                    return 0;

                if (index >= glyphs.Count)
                {
                    var last = glyphs[^1];
                    return last.DrawRectangle.Left - last.XOffset + last.XAdvance;
                }

                var glyph = glyphs[index];
                return glyph.DrawRectangle.Left - glyph.XOffset;
            }

            public int IndexAt(float x)
            {
                var glyphs = Glyphs;

                if (glyphs.Count == 0 || x <= 0)
                    return 0;

                for (int i = 0; i < glyphs.Count; i++)
                {
                    float midpoint = (CaretX(i) + CaretX(i + 1)) / 2;

                    if (x < midpoint)
                        return i;
                }

                return glyphs.Count;
            }
        }
    }
}
