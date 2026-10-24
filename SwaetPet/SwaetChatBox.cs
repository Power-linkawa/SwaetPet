using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Game.Graphics;
using osu.Game.Graphics.UserInterfaceV2;
using osuTK;
using osuTK.Graphics;

namespace SwaetPet
{
    /// <summary>
    /// 和 swaet 打字的输入框。三重入口，保证不用键盘也能开：
    ///   • <b>单击立绘本人</b>（推荐，纯鼠标）
    ///   • 快捷键 Ctrl+Shift+D（可在 lazer「按键设置 → swaet」里改）
    ///   • 设置面板里的按钮
    ///
    /// 回车发送，也可以点右边那个「发送」按钮 —— 全程不碰键盘也能把话说出去。
    ///
    /// 注意：本图层**不能**用 Alpha = 0 来隐藏（不可见的控件收不到输入事件），
    /// 而是保持可见、只把面板淡出，并用 HandlePositionalInput 控制是否吃输入。
    /// </summary>
    public partial class SwaetChatBox : CompositeDrawable
    {
        private readonly SwaetConfig config;

        private Container panel = null!;
        private SwaetTextBox input = null!;
        private SpriteText hint = null!;

        /// <summary>历史记录窗口（用户 2026-10-04 第 5 条）。</summary>
        private Container historyPanel = null!;

        private FillFlowContainer historyFlow = null!;
        private bool historyOpen;

        public bool IsOpen { get; private set; }

        public SwaetChatBox(SwaetConfig config)
        {
            this.config = config;
            RelativeSizeAxes = Axes.Both;
            Depth = float.MinValue + 2;
        }

        public override bool HandlePositionalInput => IsOpen;
        public override bool HandleNonPositionalInput => IsOpen;

        [BackgroundDependencyLoader]
        private void load()
        {
            var root = new Container { RelativeSizeAxes = Axes.Both };

            // ★ 用户 2026-10-04 第 5 条：「新增历史记录窗口，开启按钮在输入框上（左或右），
            //   可以查看自己和她说过的话」——面板贴在输入框正上方，按钮在输入框右上角。
            root.Add(historyPanel = new Container
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                Y = -296,
                Width = 760,
                Height = 320,
                Alpha = 0,
                Masking = true,
                CornerRadius = 12,
                BorderThickness = 2,
                BorderColour = new Color4(255, 102, 170, 160),
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Radius = 16,
                    Colour = new Color4(0, 0, 0, 180),
                },
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(18, 16, 22, 240) },
                    new SpriteText
                    {
                        Text = "你和她说过的（最近 16 条 · 新的在上面 · 点「记录」收起）",
                        Font = OsuFont.GetFont(Typeface.Inter, 13),
                        Colour = new Color4(255, 160, 200, 255),
                        Position = new Vector2(18, 10),
                    },
                    // ⚠️ 不用 ScrollContainer（这个 osu.Framework 版本里只有泛型版、而且抽象）——
                    //   改成"新的在最上面"、只显示最近 16 条，面板自己 Masking 掉多余部分。
                    historyFlow = new FillFlowContainer
                    {
                        Direction = FillDirection.Vertical,
                        AutoSizeAxes = Axes.Y,
                        RelativeSizeAxes = Axes.X,
                        Width = 0.95f,
                        Position = new Vector2(18, 36),
                        Spacing = new Vector2(0, 6),
                    },
                },
            });

            root.Add(panel = new Container
            {
                Anchor = Anchor.BottomCentre,
                Origin = Anchor.BottomCentre,
                // ⚠️ 别贴屏幕最底：lazer 自己的底部 UI（编辑器时间轴、选歌按钮条）会把输入框挡住
                Y = -200,
                Width = 760,
                Height = 84,
                Alpha = 0,
                Masking = true,
                CornerRadius = 12,
                BorderThickness = 2,
                BorderColour = new Color4(255, 102, 170, 200),
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Radius = 16,
                    Colour = new Color4(0, 0, 0, 180),
                },
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(18, 16, 22, 242) },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = 4,
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Child = new Box { RelativeSizeAxes = Axes.Both, Colour = new Color4(255, 102, 170, 255) },
                    },
                    hint = new SpriteText
                    {
                        Text = "和她说点什么…（回车发送）",
                        Font = OsuFont.GetFont(Typeface.Inter, 14),
                        Colour = new Color4(180, 172, 195, 255),
                        Position = new Vector2(22, 12),
                    },
                    input = new SwaetTextBox
                    {
                        Anchor = Anchor.BottomLeft,
                        Origin = Anchor.BottomLeft,
                        RelativeSizeAxes = Axes.X,
                        Width = 0.80f,
                        Height = 30,
                        Position = new Vector2(22, -12),
                        PlaceholderText = "在这里打字…",
                        OnSend = text => send(text),
                    },
                    new RoundedButton
                    {
                        Anchor = Anchor.BottomRight,
                        Origin = Anchor.BottomRight,
                        Position = new Vector2(-18, -12),
                        Size = new Vector2(110, 30),
                        Text = "发送",
                        Action = () => send(input.Text),
                    },
                    // 「记录」按钮：就在输入框上（右上角），点一下展开/收起历史。
                    new RoundedButton
                    {
                        Anchor = Anchor.TopRight,
                        Origin = Anchor.TopRight,
                        Position = new Vector2(-18, 6),
                        Size = new Vector2(66, 22),
                        Text = "记录",
                        Action = toggleHistory,
                    },
                },
            });

            InternalChild = root;
        }

        /// <summary>
        /// 历史记录面板（用户 2026-10-04 第 5 条）：点输入框右上角的「记录」展开，
        /// 里面是 `memory.json` 里最近的对话（你 / 她 / 打图场面都算，带时间标注）。
        /// </summary>
        private void toggleHistory()
        {
            historyOpen = !historyOpen;

            if (historyOpen)
                refreshHistory();

            historyPanel.FadeTo(historyOpen ? 1 : 0, 150, Easing.OutQuint);
            SwaetLog.Log(historyOpen ? "聊天记录窗口：打开" : "聊天记录窗口：收起");
        }

        private void refreshHistory()
        {
            try
            {
                historyFlow.Clear();

                var history = SwaetPlugin.Instance.Memory?.History;

                if (history == null || history.Count == 0)
                {
                    historyFlow.Add(historyLine("（还没有说过话）", new Color4(180, 172, 195, 255)));
                    return;
                }

                // 新的在最上面（不用滚动也看得见最新的）
                foreach (var m in history.Skip(Math.Max(0, history.Count - 16)).Reverse())
                {
                    string who = m.IsUser
                        ? (m.IsScene ? "（场面）" : "你")
                        : (m.IsScene ? "她（打图）" : "她");

                    Color4 colour = m.IsUser
                        ? new Color4(175, 215, 255, 255)
                        : new Color4(255, 190, 220, 255);

                    string text = $"{who}：{m.Content}";

                    if (text.Length > 62)
                        text = text.Substring(0, 62) + "…";

                    historyFlow.Add(historyLine($"{text}   ·{SwaetMemory.RelativeLabel(m)}", colour));
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "刷新聊天记录失败（已忽略）");
            }
        }

        private static SpriteText historyLine(string text, Color4 colour) => new()
        {
            Text = text,
            Font = OsuFont.GetFont(Typeface.Inter, 13),
            Colour = colour,
        };

        public void Toggle()
        {
            // 对话常驻时不再能关掉：点她只是把光标放回输入框
            if (config.ChatAlwaysOn)
            {
                FocusInput();
                return;
            }

            if (IsOpen)
                Close();
            else
                Open();
        }

        public void Open()
        {
            if (IsOpen)
                return;

            IsOpen = true;
            panel.FadeTo(1, 180, Easing.OutQuint);
            hint.Text = "和她说点什么…（回车发送）";

            // ⚠️ 常驻模式下**不要**自动抢焦点：输入框有焦点时会把按键全吃掉，
            //    那样打图就没法玩了。常驻时只显示，要打字就点她一下（点她会 FocusInput）。
            if (!config.ChatAlwaysOn)
                FocusInput();

            SwaetLog.Log("对话输入框已打开");
        }

        /// <summary>把焦点丢进输入框（鼠标点她、或对话常驻时用）。</summary>
        public void FocusInput()
        {
            try
            {
                GetContainingFocusManager()?.ChangeFocus(input);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "让输入框获得焦点失败（已忽略）");
            }
        }

        /// <summary>
        /// 放弃焦点（进入游玩时必须调用）。
        /// 否则输入框拿到焦点后，打图的按键会全部变成打字，游戏直接没法玩。
        /// </summary>
        public void Unfocus()
        {
            try
            {
                if (input.HasFocus)
                    GetContainingFocusManager()?.ChangeFocus(null);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "取消输入框焦点失败（已忽略）");
            }
        }

        /// <summary>
        /// 由监视器每帧调用：开了「对话常驻」就保证输入框一直开着。
        /// ⚠️ 但她**不在画面上**时不开（用户要求：她消失了输入框也该消失，
        ///    否则「对话常驻」会把一个关不掉的输入框留在屏幕上）。
        /// </summary>
        public void EnsureAlwaysOn()
        {
            if (config.ChatAlwaysOn && !IsOpen && SwaetPlugin.Instance.PetOverlay?.PetShouldShow == true)
                Open();
        }

        /// <summary>
        /// 强制关掉（连「对话常驻」也不拦）。
        /// 用在「她藏起来了」这种情况下 —— 否则输入框会一直挂在屏幕上，用户关不掉。
        /// </summary>
        public void ForceClose()
        {
            if (!IsOpen)
                return;

            IsOpen = false;
            panel.FadeTo(0, 180, Easing.OutQuint);
            HideHistory();
            Unfocus();
            SwaetLog.Log("她藏起来了 → 对话输入框一起收掉");
        }

        public void Close()
        {
            if (!IsOpen)
                return;

            // 对话常驻：不给关
            if (config.ChatAlwaysOn)
                return;

            IsOpen = false;
            panel.FadeTo(0, 180, Easing.OutQuint);
            HideHistory();
            Unfocus();
            SwaetLog.Log("对话输入框已关闭");
        }

        /// <summary>收起历史窗口（输入框关掉/她藏起来时一起收）。</summary>
        private void HideHistory()
        {
            if (!historyOpen)
                return;

            historyOpen = false;
            historyPanel.FadeTo(0, 150, Easing.OutQuint);
        }

        private void send(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return;

            try
            {
                SwaetPlugin.Instance.Brain?.Chat(text.Trim());
                input.Text = "";
                hint.Text = "她正在想…";
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "发送对话失败（已忽略）");
            }
        }

        /// <summary>回车即发送的文本框。</summary>
        private partial class SwaetTextBox : BasicTextBox
        {
            public Action<string>? OnSend { get; set; }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                OnCommit += (_, _) => OnSend?.Invoke(Text);
            }
        }
    }
}
