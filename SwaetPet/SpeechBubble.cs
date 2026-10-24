using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osuTK;
using osuTK.Graphics;

namespace SwaetPet
{
    /// <summary>
    /// 台词气泡。样式对齐 lazer 的深色 Overlay 风格：
    /// 近黑半透明底 + 圆角 + 左侧强调色条 + 细描边 + 白字，看着像游戏自带的东西。
    /// </summary>
    public partial class SpeechBubble : CompositeDrawable
    {
        private readonly SwaetConfig config;

        private Container box = null!;
        private Container accent = null!;
        private TextFlowContainer flow = null!;

        private string fullText = "";
        private int shownChars;
        private bool typing;
        private double nextCharTime;
        private double hideTime;

        /// <summary>
        /// 预览模式：设置面板开着的时候用。
        /// 这时候气泡**常驻不淡出**，让主人一边拖位置滑块一边看到它往哪走
        /// （以前只能在脑子里猜坐标，纯反人性）。
        /// </summary>
        private bool previewMode;

        // lazer 风格的配色
        private static readonly Color4 panel_colour = new Color4(18, 16, 22, 242);
        private static readonly Color4 border_colour = new Color4(255, 255, 255, 38);
        private static readonly Color4 accent_colour = new Color4(255, 102, 170, 255); // lazer pink
        private static readonly Color4 text_colour = new Color4(240, 238, 245, 255);
        private static readonly Color4 shadow_colour = new Color4(0, 0, 0, 120);

        /// <summary>
        /// 真正的 Anchor / Origin 由 <see cref="PetOverlay"/> 在创建时指定（TopLeft + **Centre**），
        /// 那里的对象初始化器会覆盖这里的值 —— 所以这里**不要**再设 Origin：
        /// 以前写的是 TopCentre，和实际生效的 Centre 不一致，
        /// 害得拖动气泡的参考点算错（按下去往上跳半个高度）。
        /// </summary>
        public SpeechBubble(SwaetConfig config)
        {
            this.config = config;
            AutoSizeAxes = Axes.Y;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                // 假的投影：比本体略大一圈、低透明度的深色圆角块
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 15,
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Radius = 10,
                        Colour = shadow_colour,
                    },
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = panel_colour },
                    },
                },
                box = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 12,
                    BorderThickness = 1,
                    BorderColour = border_colour,
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = panel_colour },
                        // 左侧强调色条（lazer 的粉色）
                        accent = new Container
                        {
                            RelativeSizeAxes = Axes.Y,
                            Width = 4,
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Child = new Box { RelativeSizeAxes = Axes.Both, Colour = accent_colour },
                        },
                    },
                },
                // ⚠️ 自动撑高的内容必须是外层容器的直接子元素，否则 AutoSize 算不出高度
                flow = new TextFlowContainer(t => t.Font = OsuFont.GetFont(Typeface.Inter, (float)config.BubbleFontSize, FontWeight.SemiBold))
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Padding = new MarginPadding { Horizontal = 20, Vertical = 14, Left = 24 },
                    Colour = text_colour,
                },
            };

            Alpha = 0;
        }

        public void ApplyConfig()
        {
            // 关掉气泡时直接隐藏（不影响她继续说，只是不显示）
            if (flow != null)
                flow.Colour = config.BubbleEnabled ? text_colour : new Color4(0, 0, 0, 0);

            // 正在显示的话，透明度改动立刻生效
            if (Alpha > 0)
                this.FadeTo((float)Math.Clamp(config.BubbleAlpha, 0.2, 1.0), 120, Easing.OutQuint);
        }

        protected override void Update()
        {
            base.Update();

            try
            {
                // 宽度由 PetOverlay 统一设置，这里不再自我引用计算
                if (typing)
                {
                    while (shownChars < fullText.Length && Time.Current >= nextCharTime)
                    {
                        shownChars++;
                        nextCharTime += Math.Max(4, config.TypeIntervalMs);
                    }

                    flow.Text = fullText[..shownChars];

                    if (shownChars >= fullText.Length)
                    {
                        typing = false;
                        hideTime = Time.Current + Math.Max(1, config.HoldSeconds) * 1000;
                        SwaetPlugin.Instance.PetOverlay?.SetTalking(false);
                    }
                }
                else if (!previewMode && hideTime > 0 && Time.Current >= hideTime)
                {
                    hideTime = 0;
                    this.FadeOut(400, Easing.OutQuint);
                }
            }
            catch (Exception e)
            {
                typing = false;
                SwaetLog.Error(e, "气泡更新异常（已忽略）");
            }
        }

        /// <summary>
        /// 常驻显示一段预览文字（设置面板开着时用）。
        /// 不走打字机、不自动淡出 —— 主人拖滑块的时候要能一直看着它。
        /// </summary>
        public void ShowPreview(string text)
        {
            try
            {
                previewMode = true;
                fullText = text ?? "";
                typing = false;
                shownChars = fullText.Length;
                hideTime = 0;
                flow.Text = fullText;
                this.FadeTo((float)Math.Clamp(config.BubbleAlpha, 0.2, 1.0), 180, Easing.OutQuint);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "气泡预览失败（已忽略）");
            }
        }

        /// <summary>退出预览：如果不是真的在说话，就淡出。</summary>
        public void HidePreview()
        {
            if (!previewMode)
                return;

            previewMode = false;
            fullText = "";
            shownChars = 0;
            flow.Text = "";
            hideTime = 0;
            this.FadeOut(300, Easing.OutQuint);
        }

        public void Say(string text)
        {
            try
            {
                previewMode = false;   // 真的说话时，预览让位
                fullText = text ?? "";
                hideTime = 0;

                // 打字机效果：关掉就一次性显示整句（口语化的短句其实更清爽）
                if (config.Typewriter)
                {
                    shownChars = 0;
                    typing = true;
                    nextCharTime = Time.Current + 120;
                    flow.Text = "";
                }
                else
                {
                    shownChars = fullText.Length;
                    typing = false;
                    flow.Text = fullText;
                    hideTime = Time.Current + Math.Max(1, config.HoldSeconds) * 1000;
                }

                this.FadeTo((float)Math.Clamp(config.BubbleAlpha, 0.2, 1.0), 180, Easing.OutQuint);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "气泡显示失败（已忽略）");
            }
        }
    }
}
