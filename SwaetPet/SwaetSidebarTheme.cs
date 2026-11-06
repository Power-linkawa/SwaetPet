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

namespace SwaetPet
{
    /// <summary>
    /// v0.5 的统一视觉。颜色、圆角、阴影、字体都从这里取，避免每个控件各写一套。
    /// </summary>
    internal static class SwaetTheme
    {
        public static readonly Color4 Pink = new Color4(255, 102, 170, 255);
        public static readonly Color4 PinkSoft = new Color4(255, 155, 201, 255);
        public static readonly Color4 PinkGhost = new Color4(255, 102, 170, 34);

        public static readonly Color4 PanelTop = new Color4(32, 14, 26, 251);
        public static readonly Color4 PanelBottom = new Color4(13, 7, 12, 254);
        public static readonly Color4 Card = new Color4(255, 235, 246, 13);
        public static readonly Color4 CardHover = new Color4(255, 140, 190, 28);
        public static readonly Color4 Border = new Color4(255, 181, 214, 52);
        public static readonly Color4 BorderStrong = new Color4(255, 156, 201, 105);

        public static readonly Color4 Text = new Color4(249, 240, 247, 255);
        public static readonly Color4 TextMuted = new Color4(206, 184, 199, 255);
        public static readonly Color4 TextFaint = new Color4(158, 135, 151, 255);

        public static readonly Color4 UserBubble = new Color4(255, 102, 170, 46);
        public static readonly Color4 SwaetBubble = new Color4(255, 244, 250, 12);
        public static readonly Color4 Shadow = new Color4(0, 0, 0, 135);

        public const float Corner = 16;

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

        /// <summary>半透明玻璃底：渐变填充 + 极细粉边 + 阴影。</summary>
        public static Container Glass(Vector2 size, float corner = Corner, bool strongBorder = false, float shadowRadius = 24)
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
                    Offset = new Vector2(0, 8),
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
                Colour = new Color4(255, 190, 220, 48),
            });

            return panel;
        }
    }

    /// <summary>
    /// 漂浮的 osu! 三角。每片三角有固定基准位置、幅度和相位，只做很慢的正弦漂浮。
    /// </summary>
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

    /// <summary>胶囊按钮。用于底栏、分类切换、关闭等轻动作。</summary>
    internal partial class SwaetTextButton : ClickableContainer
    {
        private readonly Container background;
        private readonly Box backgroundBox;
        private Color4 normal;
        private Color4 hover;
        private readonly OsuSpriteText label;
        private bool accent;

        /// <summary>切换主按钮的粉色强调状态（设置里的左右吸附按钮用）。</summary>
        public bool Accent
        {
            get => accent;
            set
            {
                if (accent == value)
                    return;

                accent = value;
                normal = accent ? new Color4(255, 102, 170, 108) : new Color4(255, 240, 247, 18);
                hover = accent ? new Color4(255, 102, 170, 165) : SwaetTheme.CardHover;
                background.FadeColour(Color4.White, 120, Easing.OutQuint);
                backgroundBox.FadeColour(normal, 120, Easing.OutQuint);
                background.BorderColour = accent ? new Color4(255, 152, 198, 128) : new Color4(255, 210, 232, 48);
                label.Colour = accent ? SwaetTheme.Text : SwaetTheme.TextMuted;
            }
        }

        public string Text
        {
            get => label.Text.ToString();
            set => label.Text = value;
        }

        public SwaetTextButton(string text, Action action, bool accent = false, float height = 32, float minWidth = 0,
                               IconUsage? icon = null, float fontSize = 12.5f)
        {
            Action = action;
            Height = height;
            AutoSizeAxes = Axes.X;
            Masking = true;
            CornerRadius = height / 2f;
            CornerExponent = 2f;
            this.accent = accent;

            normal = accent ? new Color4(255, 102, 170, 108) : new Color4(255, 240, 247, 18);
            hover = accent ? new Color4(255, 102, 170, 165) : SwaetTheme.CardHover;

            Add(background = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = height / 2f,
                BorderThickness = 1,
                BorderColour = accent ? new Color4(255, 152, 198, 128) : new Color4(255, 210, 232, 48),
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
                    Colour = accent ? SwaetTheme.PinkSoft : SwaetTheme.TextMuted,
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                });
            }

            label = SwaetTheme.Label(text, fontSize, accent ? SwaetTheme.Text : SwaetTheme.TextMuted, FontWeight.SemiBold);
            content.Add(label);
            Add(content);
            Padding = new MarginPadding { Horizontal = 12 };

            if (minWidth > 0)
            {
                AutoSizeAxes = Axes.None;
                Width = minWidth;
            }
        }

        protected override bool OnHover(HoverEvent e)
        {
            backgroundBox.FadeColour(hover, 140, Easing.OutQuint);
            this.ScaleTo(1.02f, 140, Easing.OutQuint);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            backgroundBox.FadeColour(normal, 180, Easing.OutQuint);
            this.ScaleTo(1f, 180, Easing.OutQuint);
            base.OnHoverLost(e);
        }
    }

    /// <summary>方形图标按钮，悬停有一层粉色玻璃。</summary>
    internal partial class SwaetIconButton : ClickableContainer
    {
        private readonly Container background;

        public SwaetIconButton(IconUsage icon, Action action, float size = 34)
        {
            Action = action;
            Size = new Vector2(size);
            Masking = true;
            CornerRadius = size / 2f;

            Add(background = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = size / 2f,
                BorderThickness = 1,
                BorderColour = new Color4(255, 205, 228, 28),
                Child = new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(255, 240, 247, 8) },
            });

            Add(new SpriteIcon
            {
                Icon = icon,
                Size = new Vector2(size * 0.42f),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Colour = SwaetTheme.TextMuted,
            });
        }

        protected override bool OnHover(HoverEvent e)
        {
            background.FadeColour(new Color4(255, 102, 170, 48), 130, Easing.OutQuint);
            this.ScaleTo(1.08f, 130, Easing.OutQuint);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            background.FadeColour(new Color4(255, 240, 247, 8), 170, Easing.OutQuint);
            this.ScaleTo(1f, 170, Easing.OutQuint);
            base.OnHoverLost(e);
        }
    }

    /// <summary>粉色小标签。</summary>
    internal partial class SwaetPill : CompositeDrawable
    {
        public SwaetPill(string text, Color4? colour = null, float fontSize = 10.5f)
        {
            AutoSizeAxes = Axes.Both;
            Masking = true;
            CornerRadius = 10;
            BorderThickness = 1;
            BorderColour = new Color4(255, 161, 203, 58);

            AddInternal(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = colour ?? SwaetTheme.PinkGhost,
            });

            AddInternal(new SpriteText
            {
                Text = text,
                Font = SwaetTheme.Ui(fontSize, FontWeight.SemiBold),
                Colour = SwaetTheme.PinkSoft,
                Margin = new MarginPadding { Horizontal = 8, Vertical = 3 },
            });
        }
    }
}
