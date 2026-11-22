using System;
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
    /// 音乐播放器专用配色。
    ///
    /// 和侧边栏那套「热粉」分开：播放器面板更大、块面更多，饱和度一高就显得脏。
    /// 这里改成暗李子底 + 灰玫瑰点缀，靠明度层次和 1px 高光做出“玻璃面板”的质感，
    /// 而不是靠粗描边和大色块。
    /// </summary>
    internal static class SwaetMusicTheme
    {
        // 面板底：上偏李子、下近黑，避免整块死黑。
        public static readonly Color4 BgTop = new Color4(24, 17, 29, 253);
        public static readonly Color4 BgBottom = new Color4(8, 5, 11, 255);

        // 顶部一层很淡的玫瑰光，模拟环境光。
        public static readonly Color4 Sheen = new Color4(255, 146, 189, 20);

        public static readonly Color4 PanelBorder = new Color4(255, 209, 230, 40);
        public static readonly Color4 PanelBorderStrong = new Color4(255, 160, 200, 108);

        public static readonly Color4 Surface = new Color4(255, 246, 251, 9);
        public static readonly Color4 SurfaceHover = new Color4(255, 176, 208, 22);
        public static readonly Color4 SurfaceActive = new Color4(238, 138, 178, 46);

        public static readonly Color4 Divider = new Color4(255, 214, 232, 22);
        public static readonly Color4 RowBorder = new Color4(255, 214, 232, 20);
        public static readonly Color4 RowHover = new Color4(255, 176, 208, 24);

        public static readonly Color4 Accent = new Color4(236, 136, 176, 255);
        public static readonly Color4 AccentLight = new Color4(255, 188, 214, 255);
        public static readonly Color4 AccentDeep = new Color4(172, 82, 116, 255);
        public static readonly Color4 AccentGhost = new Color4(236, 136, 176, 32);

        public static readonly Color4 Text = new Color4(250, 243, 249, 255);
        public static readonly Color4 TextMuted = new Color4(204, 186, 198, 255);
        public static readonly Color4 TextFaint = new Color4(148, 128, 142, 255);

        public static readonly Color4 Danger = new Color4(255, 118, 138, 255);
        public static readonly Color4 DangerGhost = new Color4(255, 118, 138, 26);

        public static readonly Color4 DiscBody = new Color4(15, 9, 17, 255);

        public const float PanelCorner = 14;
        public const float RowCorner = 10;
        public const float ControlCorner = 9;

        public static EdgeEffectParameters Shadow(float radius = 20, float alpha = 0.55f)
            => new EdgeEffectParameters
            {
                Type = EdgeEffectType.Shadow,
                Radius = radius,
                Colour = new Color4(0, 0, 0, (byte)(255 * alpha)),
                Offset = new Vector2(0, 8),
            };

        /// <summary>面板内的一块“玻璃”：淡色底 + 1px 边，可选阴影。</summary>
        public static Container Glass(float radius, Color4? fill = null, Color4? border = null, bool shadow = false)
        {
            var panel = new Container
            {
                Masking = true,
                CornerRadius = radius,
                CornerExponent = 2.2f,
                BorderThickness = 1,
                BorderColour = border ?? RowBorder,
            };

            panel.Add(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = fill ?? Surface,
            });

            if (shadow)
                panel.EdgeEffect = Shadow();

            return panel;
        }
    }

    /// <summary>
    /// 播放器顶部的胶囊标签：图标 + 两个字。比纯图标方块更像“播放器”，也更好认。
    /// </summary>
    internal partial class SwaetMusicTab : ClickableContainer
    {
        private readonly Container background;
        private readonly Box fill;
        private readonly SpriteIcon icon;
        private readonly OsuSpriteText label;
        private bool active;
        private bool compact;

        /// <summary>窄面板时只留图标，别把音量条挤出去。</summary>
        public bool Compact
        {
            set
            {
                if (compact == value)
                    return;

                compact = value;
                label.Alpha = value ? 0 : 1;
                Width = value ? 30 : 52;
            }
        }

        public bool Accent
        {
            get => active;
            set
            {
                if (active == value)
                    return;

                active = value;
                apply();
            }
        }

        public SwaetMusicTab(IconUsage glyph, string text, Action action)
        {
            Action = action;
            Size = new Vector2(52, 26);
            Masking = true;
            CornerRadius = 13;
            CornerExponent = 2.2f;

            Add(background = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = 13,
                BorderThickness = 1,
                BorderColour = Color4.Transparent,
                Child = fill = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Transparent },
            });

            Add(new FillFlowContainer
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(4, 0),
                Children = new Drawable[]
                {
                    icon = new SpriteIcon
                    {
                        Icon = glyph,
                        Size = new Vector2(10),
                        Colour = SwaetMusicTheme.TextMuted,
                    },
                    label = new OsuSpriteText
                    {
                        Text = text,
                        Font = SwaetTheme.Chinese(9.5f, FontWeight.SemiBold),
                        Colour = SwaetMusicTheme.TextFaint,
                    },
                },
            });

            apply();
        }

        private void apply()
        {
            if (background == null)
                return;

            var fillColour = active ? new Color4(236, 136, 176, 46) : Color4.Transparent;
            var borderColour = active ? new Color4(255, 188, 214, 96) : Color4.Transparent;
            var iconColour = active ? SwaetMusicTheme.AccentLight : SwaetMusicTheme.TextMuted;
            var labelColour = active ? SwaetMusicTheme.Text : SwaetMusicTheme.TextFaint;

            // 构造期间（还没加载）直接赋值；加载后用过渡，避免首帧不亮。
            if (!IsLoaded)
            {
                fill.Colour = fillColour;
                background.BorderColour = borderColour;
                icon.Colour = iconColour;
                label.Colour = labelColour;
                return;
            }

            fill.FadeColour(fillColour, 140, Easing.OutQuint);
            background.BorderColour = borderColour;
            icon.FadeColour(iconColour, 140, Easing.OutQuint);
            label.FadeColour(labelColour, 140, Easing.OutQuint);
        }

        protected override bool OnHover(HoverEvent e)
        {
            if (!active)
            {
                fill.FadeColour(SwaetMusicTheme.SurfaceHover, 120, Easing.OutQuint);
                background.BorderColour = SwaetMusicTheme.RowBorder;
            }

            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            apply();
            base.OnHoverLost(e);
        }
    }
}
