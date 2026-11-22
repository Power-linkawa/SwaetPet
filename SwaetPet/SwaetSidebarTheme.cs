using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace SwaetPet
{
    /// <summary>
    /// v0.5 的统一视觉。颜色、圆角、阴影、字体都从这里取，避免每个控件各写一套�?    /// </summary>
    internal static class SwaetTheme
    {
        public static readonly Color4 Pink = new Color4(255, 102, 170, 255);
        public static readonly Color4 PinkSoft = new Color4(255, 155, 201, 255);
        public static readonly Color4 PinkGhost = new Color4(255, 102, 170, 34);

        public static readonly Color4 PanelTop = new Color4(28, 14, 23, 250);
        public static readonly Color4 PanelBottom = new Color4(12, 7, 11, 253);
        public static readonly Color4 Card = new Color4(255, 245, 250, 8);
        public static readonly Color4 CardHover = new Color4(255, 140, 190, 24);
        public static readonly Color4 Border = new Color4(255, 181, 214, 34);
        public static readonly Color4 BorderStrong = new Color4(255, 156, 201, 74);

        // 分隔线 / 表面色：向 lazer 的 OverlayColourProvider 靠——少描边、多靠层级和 1px 线分隔。
        public static readonly Color4 Divider = new Color4(255, 190, 220, 22);
        public static readonly Color4 DividerStrong = new Color4(255, 190, 220, 36);
        public static readonly Color4 Surface = new Color4(255, 245, 250, 6);
        public static readonly Color4 SurfaceHover = new Color4(255, 245, 250, 12);
        public static readonly Color4 AccentFill = new Color4(255, 102, 170, 235);

        public static readonly Color4 Text = new Color4(249, 240, 247, 255);
        public static readonly Color4 TextMuted = new Color4(206, 184, 199, 255);
        public static readonly Color4 TextFaint = new Color4(158, 135, 151, 255);

        public static readonly Color4 UserBubble = new Color4(255, 102, 170, 50);
        public static readonly Color4 SwaetBubble = new Color4(255, 244, 250, 18);
        public static readonly Color4 Shadow = new Color4(0, 0, 0, 135);

        public const float Corner = 12;
        public const float CardCorner = 10;
        public const float ControlCorner = 5;

        public static FontUsage Display(float size = 22, FontWeight weight = FontWeight.Bold)
            => OsuFont.GetFont(Typeface.TorusAlternate, size, weight);

        public static FontUsage Ui(float size = 14, FontWeight weight = FontWeight.Medium)
            => OsuFont.GetFont(Typeface.Torus, size, weight);

        public static FontUsage Chinese(float size = 14, FontWeight weight = FontWeight.Medium)
            => OsuFont.GetFont(Typeface.Inter, size, weight);

        public static OsuSpriteText Label(string text, float size = 13, Color4? colour = null, FontWeight weight = FontWeight.Medium)
            => new OsuSpriteText
            {
                Text = text,
                Font = Chinese(size, weight),
                Colour = colour ?? Text,
            };

        public static OsuSpriteText Latin(string text, float size = 14, Color4? colour = null, FontWeight weight = FontWeight.Bold)
            => new OsuSpriteText
            {
                Text = text,
                Font = Ui(size, weight),
                Colour = colour ?? Text,
            };

        /// <summary>半透明玻璃底：渐变填充 + 极细粉边 + 阴影�?/summary>
        public static Container Glass(Vector2 size, float corner = Corner, bool strongBorder = false, float shadowRadius = 18)
        {
            var panel = new Container
            {
                Size = size,
                Masking = true,
                CornerRadius = corner,
                CornerExponent = 2.2f,
                BorderThickness = 1,
                BorderColour = strongBorder ? BorderStrong : Border,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Radius = shadowRadius,
                    Colour = Shadow,
                    Offset = new Vector2(0, 6),
                },
            };

            panel.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = ColourInfo.GradientVertical(PanelTop, PanelBottom),
            });

            panel.Add(new Box
            {
                RelativeSizeAxes = Axes.X,
                Height = 1,
                Colour = Divider,
            });

            return panel;
        }
    }

    /// <summary>
    /// 漂浮�?osu! 三角。每片三角有固定基准位置、幅度和相位，只做很慢的正弦漂浮�?    /// </summary>
    internal partial class SwaetTriangleField : CompositeDrawable
    {
        private readonly List<(Triangle Triangle, Vector2 Base, float Phase, float Speed, float Rotation, float Amplitude)> pieces = new();

        private static readonly (float X, float Y, float Size, float Alpha, float Rotation)[] layout =
        {
            (0.10f, 0.11f, 34, 0.24f, -24),
            (0.82f, 0.08f, 58, 0.20f, 11),
            (0.92f, 0.34f, 26, 0.22f, 38),
            (0.06f, 0.48f, 24, 0.18f, -8),
            (0.74f, 0.61f, 44, 0.20f, 26),
            (0.17f, 0.73f, 62, 0.18f, -15),
            (0.88f, 0.86f, 34, 0.24f, 9),
            (0.34f, 0.93f, 22, 0.20f, 42),
            (0.55f, 0.21f, 24, 0.18f, -35),
            (0.46f, 0.52f, 16, 0.22f, 20),
            (0.62f, 0.78f, 30, 0.18f, -10),
            (0.25f, 0.28f, 70, 0.10f, 18),
        };

        [BackgroundDependencyLoader]
        private void load()
        {
            RelativeSizeAxes = Axes.Both;
            Masking = true;
            CornerRadius = SwaetTheme.Corner;

            for (int i = 0; i < layout.Length; i++)
            {
                var (x, y, size, alpha, rotation) = layout[i];

                var triangle = new Triangle
                {
                    Size = new Vector2(size),
                    Colour = new Color4(255, 122, 180, alpha),
                    Origin = Anchor.Centre,
                    Position = Vector2.Zero,
                    Rotation = rotation,
                    Blending = BlendingParameters.Additive,
                };

                pieces.Add((triangle, new Vector2(x, y), i * 0.83f, 0.35f + i * 0.045f, rotation, 6 + i % 3 * 3));
                AddInternal(triangle);
            }
        }

        protected override void Update()
        {
            base.Update();

            double t = Time.Current / 1000.0;

            foreach (var p in pieces)
            {
                float wave = (float)Math.Sin(t * p.Speed + p.Phase);
                float drift = (float)Math.Cos(t * p.Speed * 0.7f + p.Phase) * p.Amplitude * 0.6f;

                p.Triangle.Position = p.Base * new Vector2(DrawWidth, DrawHeight) + new Vector2(drift, wave * p.Amplitude);
                p.Triangle.Rotation = p.Rotation + (float)Math.Sin(t * p.Speed * 0.5f + p.Phase) * 4;
                p.Triangle.Alpha = 0.75f + 0.25f * (float)Math.Sin(t * p.Speed + p.Phase);
            }
        }
    }

    /// <summary>胶囊按钮。用于底栏、分类切换、关闭等轻动作�?/summary>
    internal partial class SwaetTextButton : ClickableContainer
    {
        private readonly Container background;
        private readonly Box backgroundBox;
        private Color4 normal;
        private Color4 hover;
        private readonly OsuSpriteText label;
        private bool accent;
        private readonly bool danger;

        /// <summary>切换主按钮的粉色强调状态（设置里的左右吸附按钮用）�?/summary>
        public bool Accent
        {
            get => accent;
            set
            {
                if (accent == value)
                    return;

                accent = value;
                normal = accent ? SwaetTheme.AccentFill : SwaetTheme.Surface;
                hover = accent ? new Color4(255, 140, 190, 248) : SwaetTheme.SurfaceHover;
                background.FadeColour(Color4.White, 120, Easing.OutQuint);
                backgroundBox.FadeColour(normal, 120, Easing.OutQuint);
                background.BorderColour = Color4.Transparent;
                label.Colour = accent ? SwaetTheme.Text : SwaetTheme.TextMuted;
            }
        }

        public string Text
        {
            get => label.Text.ToString();
            set => label.Text = value;
        }

        public SwaetTextButton(string text, Action action, bool accent = false, float height = 30, float minWidth = 0,
                               IconUsage? icon = null, float fontSize = 11.5f, bool danger = false, float? corner = null)
        {
            Action = action;
            Height = height;
            AutoSizeAxes = Axes.X;
            Masking = true;
            float radius = corner ?? SwaetTheme.ControlCorner;
            CornerRadius = radius;
            CornerExponent = 2f;
            this.accent = accent;
            this.danger = danger;

            normal = danger
                ? new Color4(255, 86, 112, 40)
                : accent
                    ? SwaetTheme.AccentFill
                    : SwaetTheme.Surface;

            hover = danger
                ? new Color4(255, 86, 112, 72)
                : accent
                    ? new Color4(255, 140, 190, 248)
                    : SwaetTheme.SurfaceHover;

            Add(background = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = radius,
                BorderThickness = 0,
                Child = backgroundBox = new Box { RelativeSizeAxes = Axes.Both, Colour = normal },
            });

            var content = new FillFlowContainer
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 0),
            };

            if (icon != null)
            {
                content.Add(new SpriteIcon
                {
                    Icon = icon.Value,
                    Size = new Vector2(12),
                    Colour = danger
                        ? new Color4(255, 190, 200, 255)
                        : accent
                            ? SwaetTheme.Text
                            : SwaetTheme.TextMuted,
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                });
            }

            label = SwaetTheme.Label(text, fontSize,
                danger
                    ? new Color4(255, 200, 208, 255)
                    : accent
                        ? SwaetTheme.Text
                        : SwaetTheme.TextMuted,
                FontWeight.SemiBold);
            content.Add(label);
            Add(content);
            Padding = new MarginPadding { Horizontal = 10 };

            if (minWidth > 0)
            {
                AutoSizeAxes = Axes.None;
                Width = minWidth;
            }
        }

        protected override bool OnHover(HoverEvent e)
        {
            backgroundBox.FadeColour(hover, 140, Easing.OutQuint);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            backgroundBox.FadeColour(normal, 180, Easing.OutQuint);
            base.OnHoverLost(e);
        }
    }

    /// <summary>方形图标按钮，悬停有一层粉色玻璃�?/summary>
    internal partial class SwaetIconButton : ClickableContainer
    {
        private readonly Container background;
        private readonly Box backgroundBox;
        private readonly SpriteIcon iconSprite;
        private readonly bool glow;
        private bool accent;

        /// <summary>粉色强调（发送、设置、当前标签页）。</summary>
        public bool Accent
        {
            get => accent;
            set
            {
                if (accent == value)
                    return;

                accent = value;
                backgroundBox.FadeColour(value ? SwaetTheme.AccentFill : (IsHovered ? SwaetTheme.SurfaceHover : Color4.Transparent), 140, Easing.OutQuint);
                background.BorderColour = value ? new Color4(255, 190, 218, 90) : Color4.Transparent;
                iconSprite.FadeColour(value ? SwaetTheme.Text : SwaetTheme.TextMuted, 140, Easing.OutQuint);
            }
        }

        /// <summary>切换图标（全屏按钮进入 / 退出时用）。</summary>
        public IconUsage Icon
        {
            get => iconSprite.Icon;
            set => iconSprite.Icon = value;
        }

        /// <summary>动态换色（收藏的星、播放器的图标）�?/summary>
        public Color4 IconColour
        {
            get => iconSprite.Colour;
            set => iconSprite.Colour = value;
        }

        /// <param name="corner">圆角；传 size/2 就是圆形按钮（播放器用）。</param>
        /// <param name="glow">悬停时轻轻放大，适合面板上的主按钮。</param>
        public SwaetIconButton(IconUsage icon, Action action, float size = 32, float? corner = null, bool glow = false)
        {
            Action = action;
            Size = new Vector2(size);
            Masking = true;
            CornerRadius = corner ?? SwaetTheme.ControlCorner;
            this.glow = glow;

            Add(background = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = corner ?? SwaetTheme.ControlCorner,
                BorderThickness = 1,
                BorderColour = Color4.Transparent,
                Child = backgroundBox = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Transparent },
            });

            Add(iconSprite = new SpriteIcon
            {
                Icon = icon,
                Size = new Vector2(size * 0.44f),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Colour = SwaetTheme.TextMuted,
            });
        }

        protected override bool OnHover(HoverEvent e)
        {
            backgroundBox.FadeColour(accent ? new Color4(255, 140, 190, 250) : SwaetTheme.SurfaceHover, 130, Easing.OutQuint);
            background.BorderColour = accent ? new Color4(255, 200, 224, 120) : new Color4(255, 190, 218, 40);

            if (glow)
                this.ScaleTo(1.08f, 120, Easing.OutQuint);

            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            backgroundBox.FadeColour(accent ? SwaetTheme.AccentFill : Color4.Transparent, 170, Easing.OutQuint);
            background.BorderColour = accent ? new Color4(255, 190, 218, 90) : Color4.Transparent;

            if (glow)
                this.ScaleTo(1f, 160, Easing.OutQuint);

            base.OnHoverLost(e);
        }
    }

    /// <summary>
    /// 会转�?CD。侧边栏版本号旁边的小播放器按钮和播放器里的封面都用它�?    /// 唱片本身近似中心对称，所以额外放一颗偏离圆心的小点，让“在转”一眼可见�?    /// </summary>
    internal partial class SwaetDiscVisual : CompositeDrawable
    {
        private readonly Container disc;
        private readonly SpriteIcon glyph;
        private readonly Circle orbit;
        private bool active;

        public bool Active
        {
            get => active;
            set
            {
                if (active == value)
                    return;

                active = value;
                glyph.FadeColour(active ? SwaetTheme.PinkSoft : SwaetTheme.TextMuted, 160, Easing.OutQuint);
                orbit.FadeColour(active ? SwaetTheme.Pink : new Color4(255, 155, 201, 90), 160, Easing.OutQuint);
            }
        }

        public SwaetDiscVisual(float size = 22)
        {
            Size = new Vector2(size);

            // 底盘：一圈暗玻璃，避免在亮曲绘上糊成一片。
            AddInternal(new Circle
            {
                RelativeSizeAxes = Axes.Both,
                Colour = new Color4(12, 7, 11, 242),
            });

            AddInternal(new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = size / 2f,
                BorderThickness = 1,
                BorderColour = new Color4(255, 181, 214, 78),
            });

            disc = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            };

            glyph = new SpriteIcon
            {
                Icon = FontAwesome.Solid.CompactDisc,
                Size = new Vector2(size * 0.80f),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Colour = SwaetTheme.TextMuted,
            };

            disc.Add(glyph);

            orbit = new Circle
            {
                Size = new Vector2(Math.Max(2f, size * 0.12f)),
                Anchor = Anchor.TopCentre,
                Origin = Anchor.Centre,
                Y = size * 0.12f,
                Colour = new Color4(255, 155, 201, 90),
            };

            disc.Add(orbit);
            AddInternal(disc);

            // 中心孔。
            AddInternal(new Circle
            {
                Size = new Vector2(Math.Max(3f, size * 0.18f)),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Colour = new Color4(8, 4, 8, 235),
            });
        }

        protected override void Update()
        {
            base.Update();

            if (!IsPresent)
                return;

            // 播放时转得快一点；暂停也慢慢转，保持“播放器是活的”。
            disc.Rotation += (float)(Time.Elapsed * (active ? 0.12 : 0.015));
        }
    }

    /// <summary>版本号右边的�?CD 按钮：点开 / 收起音乐播放器�?/summary>
    internal partial class SwaetDiscButton : ClickableContainer
    {
        private readonly SwaetDiscVisual visual;
        private bool active;

        public bool Active
        {
            get => active;
            set
            {
                if (active == value)
                    return;

                active = value;
                visual.Active = value;
            }
        }

        public SwaetDiscButton(Action action, float size = 22)
        {
            Action = action;
            Size = new Vector2(size);
            Masking = true;
            CornerRadius = size / 2f;

            Add(visual = new SwaetDiscVisual(size)
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            });
        }

        protected override bool OnHover(HoverEvent e)
        {
            this.ScaleTo(1.14f, 130, Easing.OutQuint);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            this.ScaleTo(1f, 170, Easing.OutQuint);
            base.OnHoverLost(e);
        }
    }

    /// <summary>粉色小标签�?/summary>
    /// <summary>细长的进度 / 音量条，播放器顶栏和展开面板共用。</summary>
    internal partial class SwaetSeekBar : CompositeDrawable
    {
        private readonly Container track;
        private readonly Box fill;
        private readonly Circle thumb;
        private double value;
        private bool dragging;

        public event Action<double>? ValueChanged;

        public bool Dragging => dragging;

        public override bool HandlePositionalInput => true;

        public SwaetSeekBar(float thumbSize = 9)
        {
            Height = 16;

            AddInternal(track = new Container
            {
                RelativeSizeAxes = Axes.X,
                Width = 1,
                Height = 3,
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Masking = true,
                CornerRadius = 1.5f,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = new Color4(255, 240, 247, 26),
                    },
                    fill = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Width = 0,
                        Colour = ColourInfo.GradientHorizontal(SwaetMusicTheme.AccentDeep, SwaetMusicTheme.AccentLight),
                    },
                },
            });

            AddInternal(thumb = new Circle
            {
                Size = new Vector2(thumbSize),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.Centre,
                Colour = SwaetMusicTheme.AccentLight,
            });
        }

        public void SetValue(double newValue)
        {
            value = Math.Clamp(newValue, 0, 1);
            updateVisuals();
        }

        private void updateVisuals()
        {
            if (track == null)
                return;

            fill.Width = (float)value;
            thumb.X = (float)(value * DrawWidth);
        }

        protected override void Update()
        {
            base.Update();
            updateVisuals();
        }

        private void apply(Vector2 screenPosition)
        {
            float x = ToLocalSpace(screenPosition).X;
            double next = Math.Clamp(x / Math.Max(1, DrawWidth), 0, 1);

            if (Math.Abs(next - value) < 0.0001)
                return;

            value = next;
            updateVisuals();
            ValueChanged?.Invoke(value);
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button != MouseButton.Left)
                return false;

            dragging = true;
            apply(e.ScreenSpaceMousePosition);
            return true;
        }

        protected override bool OnDragStart(DragStartEvent e) => true;

        protected override void OnDrag(DragEvent e)
        {
            apply(e.ScreenSpaceMousePosition);
        }

        protected override void OnDragEnd(DragEndEvent e)
        {
            dragging = false;
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            if (e.Button == MouseButton.Left)
                dragging = false;
        }
    }

    internal partial class SwaetPill : CompositeDrawable
    {
        private readonly Box background;
        private readonly SpriteText label;

        public SwaetPill(string text, Color4? colour = null, float fontSize = 9f, Color4? textColour = null)
        {
            AutoSizeAxes = Axes.Both;
            Masking = true;
            CornerRadius = 4;
            BorderThickness = 0;

            background = new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = colour ?? SwaetTheme.PinkGhost,
            };
            AddInternal(background);

            label = new SpriteText
            {
                Text = text,
                Font = SwaetTheme.Ui(fontSize, FontWeight.SemiBold),
                Colour = textColour ?? SwaetTheme.PinkSoft,
                Margin = new MarginPadding { Horizontal = 6, Vertical = 2 },
            };
            AddInternal(label);
        }

        /// <summary>状态胶囊用：文字和底色都能随运行状态变（ONLINE / OFFLINE / 未连接）。</summary>
        public void SetState(string text, Color4 backgroundColour, Color4 textColour)
        {
            if (label.Text != text)
                label.Text = text;

            background.Colour = backgroundColour;
            label.Colour = textColour;
        }
    }
}
