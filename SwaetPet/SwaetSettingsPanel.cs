using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Localisation;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Input.Bindings;
using osu.Game.Overlays.Settings;
using osu.Game.Overlays.Settings.Sections.Input;
using Realms;

namespace SwaetPet
{
    /// <summary>
    /// swaet 的全部设置内容。它挂在 **lazer 原生设置界面 → 侧栏「游戏」下面的 ♡ swaet 桌宠** 上
    /// （见 <see cref="SwaetRuleset.CreateSettings"/>），位置和 osu! / osu!taiko / osu!mania 那几项一样。
    ///
    /// 结构：<c>RulesetSection</c> → <c>RulesetSettingsSubsection</c>（本类）→ 若干
    /// <c>SettingsSubsection</c>（分组）→ <c>SettingsItemV2(FormTextBox / FormCheckBox / FormSliderBar / FormDropdown / FormButton)</c>。
    ///
    /// ⚠️ 基类把 <c>Header</c> / <c>CreateHeader()</c> 都 sealed 成空的了（标题由外面的
    /// <c>RulesetSection</c> 提供），所以分组只能靠**嵌套 SettingsSubsection**。
    /// 实测 osu.Framework 的 <c>SearchContainer.matchSubTree</c> 会递归到子级，搜索照样能过滤到每个设置项。
    ///
    /// 分组顺序＝使用频率从高到低：基本 → 快捷键 → 对话 → AI → 人设 → 外观 → 吐槽 → 语音 → 调试。
    /// </summary>
    public partial class SwaetRulesetSettingsSubsection : RulesetSettingsSubsection
    {
        // 告诉桌宠图层「设置页开着」：它会强制显示立绘，并让气泡进入常驻预览
        // —— 这样主人拖「气泡微调」时能当场看到气泡往哪走（原来只能对着数字猜）。
        protected override void LoadComplete()
        {
            base.LoadComplete();
            SwaetPlugin.Instance.PetOverlay?.SetSettingsPageOpen(true);
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (isDisposing)
                SwaetPlugin.Instance.PetOverlay?.SetSettingsPageOpen(false);
        }
        public SwaetRulesetSettingsSubsection(SwaetRuleset ruleset)
            : base(ruleset)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(new SwaetBasicSubsection());
            Add(new SwaetHotkeySubsection());
            Add(new SwaetChatSubsection());
            Add(new SwaetIdleSubsection());
            Add(new SwaetAiSubsection());
            Add(new SwaetWebSubsection());
            Add(new SwaetLiveSubsection());
            Add(new SwaetPersonaSubsection());
            Add(new SwaetPetAppearanceSubsection());
            Add(new SwaetBubbleSubsection());
            Add(new SwaetTriggerTimingSubsection());
            Add(new SwaetTriggerThrottleSubsection());
            Add(new SwaetVoiceSubsection());
            Add(new SwaetLevelSubsection());
            Add(new SwaetDebugSubsection());
        }
    }

    // ======================================================================
    //  基本
    // ======================================================================

    public partial class SwaetBasicSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "基本";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("启用桌宠",
                () => SwaetSettingsUi.Config.Enabled, v => SwaetSettingsUi.Config.Enabled = v,
                hint: "关掉则完全隐身",
                keywords: new[] { "enable", "启用", "开关", "隐身" }));

            Add(SwaetSettingsUi.Checkbox("立绘常驻（所有界面都显示）",
                () => SwaetSettingsUi.Config.PetAlwaysOn, v => SwaetSettingsUi.Config.PetAlwaysOn = v,
                hint: "关掉则只在打图/结算出现",
                keywords: new[] { "常驻", "always", "显示", "主菜单", "选歌" }));

            Add(SwaetSettingsUi.Checkbox("只在 osu!mania 出现",
                () => SwaetSettingsUi.Config.OnlyMania, v => SwaetSettingsUi.Config.OnlyMania = v,
                hint: "关掉则其它模式也出现",
                keywords: new[] { "mania", "模式", "only" }));

            Add(SwaetSettingsUi.Checkbox("打图时隐藏立绘（只听声音）",
                () => SwaetSettingsUi.Config.HidePetDuringGameplay, v => SwaetSettingsUi.Config.HidePetDuringGameplay = v,
                hint: "她照样会说话 / 念语音",
                keywords: new[] { "隐藏", "hide", "挡", "声音" }));

            Add(SwaetSettingsUi.Checkbox("允许用鼠标拖动立绘",
                () => SwaetSettingsUi.Config.AllowDrag, v => SwaetSettingsUi.Config.AllowDrag = v,
                hint: "关掉后鼠标穿透",
                keywords: new[] { "拖动", "drag", "鼠标", "移动" }));

            Add(SwaetSettingsUi.Button("重置立绘位置", danger: true, action: () =>
                {
                    var d = new SwaetConfig();
                    SwaetSettingsUi.Config.PetX = d.PetX;
                    SwaetSettingsUi.Config.PetY = d.PetY;
                    SwaetSettingsUi.Config.BubbleX = d.BubbleX;
                    SwaetSettingsUi.Config.BubbleY = d.BubbleY;
                    SwaetSettingsUi.Config.BubbleOffsetX = d.BubbleOffsetX;
                    SwaetSettingsUi.Config.BubbleOffsetY = d.BubbleOffsetY;
                    SwaetSettingsUi.Config.BubbleFollowPet = d.BubbleFollowPet;
                    SwaetSettingsUi.Apply();
                },
                keywords: new[] { "重置", "位置", "reset", "position" }));
        }
    }

    // ======================================================================
    //  快捷键
    // ======================================================================

    /// <summary>
    /// 「快捷键」分组。直接用 lazer 原版的 <see cref="KeyBindingsSubsection"/>：
    /// 每个动作一行、点键位就能改、自带冲突提示和「恢复默认」按钮，改动实时写进 realm。
    ///
    /// 动作列表来自 <see cref="SwaetRuleset.GetDefaultKeyBindings"/>，
    /// 和 lazer 的「设置 → 按键设置 → swaet」是**同一批数据**（在哪改都一样）。
    /// </summary>
    public partial class SwaetHotkeySubsection : KeyBindingsSubsection
    {
        protected override LocalisableString Header => "快捷键";

        protected override bool AutoAdvanceTarget => true;

        public SwaetHotkeySubsection()
        {
            // init 属性可以在自己的构造函数里赋值
            Defaults = new SwaetRuleset().GetDefaultKeyBindings();
        }

        protected override IEnumerable<RealmKeyBinding> GetKeyBindings(Realm realm)
            => realm.All<RealmKeyBinding>().Where(b => b.RulesetName == "swaet");

        protected override KeyBindingRow CreateKeyBindingRow(object action, IEnumerable<KeyBinding> defaults)
            => new KeyBindingRow(action)
            {
                AllowMainMouseButtons = true,
                Defaults = defaults.Select(d => d.KeyCombination),
            };
    }

    // ======================================================================
    //  对话与记忆
    // ======================================================================

    public partial class SwaetChatSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "对话与记忆";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("对话常驻（输入框一直开着）",
                () => SwaetSettingsUi.Config.ChatAlwaysOn, v => SwaetSettingsUi.Config.ChatAlwaysOn = v,
                hint: "常驻时不用每次点她",
                keywords: new[] { "对话", "聊天", "常驻", "chat", "输入框" }));

            Add(SwaetSettingsUi.Button("打开 / 关闭对话框", () => SwaetPlugin.Instance.ToggleChat(),
                keywords: new[] { "对话", "聊天", "chat", "输入框" }));

            Add(SwaetSettingsUi.Slider("记住多少轮对话",
                () => SwaetSettingsUi.Config.MemoryRounds, v =>
                {
                    SwaetSettingsUi.Config.MemoryRounds = (int)v;
                    SwaetMemory.MaxMessages = Math.Max(0, (int)v) * 2;
                },
                0, 50, 1, hint: "1 轮 = 你一句 + 她一句",
                format: "0",
                keywords: new[] { "记忆", "轮数", "memory", "历史" }));

            Add(SwaetSettingsUi.ReadOnly("她的记忆",
                () =>
                {
                    var m = SwaetPlugin.Instance.Memory;
                    if (m == null) return "还没加载";
                    int chat = m.History.Count(x => !x.IsScene);
                    int scene = m.History.Count(x => x.IsScene);
                    return $"聊天 {chat} 条 · 打图记录 {scene} 条 · 长期笔记 {m.Notes.Count} 条";
                },
                keywords: new[] { "记忆", "memory" }));

            Add(SwaetSettingsUi.Button("清空她的记忆", danger: true, action: () => SwaetPlugin.Instance.Memory?.Forget(),
                keywords: new[] { "清空", "记忆", "forget" }));

            Add(SwaetSettingsUi.Button("重新读取账号数据", () => SwaetPlugin.Instance.RefreshProfile(allowFetch: true),
                keywords: new[] { "账号", "pp", "排名", "统计" }));
        }
    }

    // ======================================================================
    //  主动搭话（选歌界面 / 日常）
    // ======================================================================

    public partial class SwaetIdleSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "主动搭话";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("在选歌界面评价选图和其他人的成绩",
                () => SwaetSettingsUi.Config.CommentOnSongSelect, v => SwaetSettingsUi.Config.CommentOnSongSelect = v,
                hint: "会读排行榜（榜首是谁、你排第几）",
                keywords: new[] { "选歌", "排行榜", "成绩", "其他人", "榜单", "select" }));

            Add(SwaetSettingsUi.Slider("选歌界面多久说一句（秒）",
                () => SwaetSettingsUi.Config.SongSelectIntervalSeconds, v => SwaetSettingsUi.Config.SongSelectIntervalSeconds = (int)v,
                0, 600, 15, hint: "0 = 不说，换图会提前说一句", format: "0",
                keywords: new[] { "选歌", "间隔", "频率" }));

            Add(SwaetSettingsUi.Checkbox("日常闲聊（没在打图时自己找话说）",
                () => SwaetSettingsUi.Config.IdleChatter, v => SwaetSettingsUi.Config.IdleChatter = v,
                hint: "聊时间、当前界面、你在忙什么",
                keywords: new[] { "日常", "闲聊", "聊天", "idle" }));

            Add(SwaetSettingsUi.Slider("日常闲聊间隔（秒）",
                () => SwaetSettingsUi.Config.IdleIntervalSeconds, v => SwaetSettingsUi.Config.IdleIntervalSeconds = (int)v,
                0, 1200, 30, hint: "0 = 不说", format: "0",
                keywords: new[] { "日常", "间隔", "频率" }));

            Add(SwaetSettingsUi.Checkbox("感知你在做什么（读前台窗口标题）",
                () => SwaetSettingsUi.Config.SenseForegroundWindow, v => SwaetSettingsUi.Config.SenseForegroundWindow = v,
                hint: "只读窗口标题，不截屏",
                keywords: new[] { "窗口", "前台", "在做什么", "ocr" }));

            Add(SwaetSettingsUi.Checkbox("读图（截图给能识图的模型看）",
                () => SwaetSettingsUi.Config.ReadScreen, v => SwaetSettingsUi.Config.ReadScreen = v,
                hint: "需要能识图的模型（flash 支持）",
                keywords: new[] { "读图", "截图", "视觉", "vision", "识图", "屏幕" }));

            Add(SwaetSettingsUi.Slider("读图间隔（秒）",
                () => SwaetSettingsUi.Config.ReadScreenIntervalSeconds, v => SwaetSettingsUi.Config.ReadScreenIntervalSeconds = (int)v,
                0, 900, 30, hint: "0 = 不读", format: "0",
                keywords: new[] { "读图", "间隔", "频率", "截图" }));

            Add(SwaetSettingsUi.Checkbox("实时感官（看见界面 / 听见音乐和判定音）",
                () => SwaetSettingsUi.Config.LiveSenses, v => SwaetSettingsUi.Config.LiveSenses = v,
                hint: "她随时知道你在哪个界面、打到第几秒、音乐停没停、刚才那几下打中没有；只读游戏状态，不截图、不录音",
                keywords: new[] { "感官", "实时", "看见", "听见", "音乐", "senses" }));

            Add(SwaetSettingsUi.Checkbox("聊天时允许她看一眼屏幕（截图）",
                () => SwaetSettingsUi.Config.LookInChat, v => SwaetSettingsUi.Config.LookInChat = v,
                hint: "你说「你看看 / 截图」或她自己说要看时才截一张；要能识图的模型（flash 支持）",
                keywords: new[] { "看屏幕", "截图", "看图", "识图", "look" }));
        }
    }

    // ======================================================================
    //  联网搜索（用户 2026-10-04：「把真正的联网搜索接上」）
    // ======================================================================

    public partial class SwaetWebSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "联网搜索";

        private static readonly string[] providers = { "deepseek", "bing", "tavily", "bocha", "serper", "exa", "duckduckgo", "custom" };

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("允许她联网查",
                () => SwaetSettingsUi.Config.WebSearchEnabled, v => SwaetSettingsUi.Config.WebSearchEnabled = v,
                hint: "他让你查、或她自己要求查时才会真的发请求；关掉她就只能如实说没法上网",
                keywords: new[] { "搜索", "联网", "web", "search", "查" }));

            Add(SwaetSettingsUi.Checkbox("自动判断该不该查（推荐）",
                () => SwaetSettingsUi.Config.WebSearchAuto, v => SwaetSettingsUi.Config.WebSearchAuto = v,
                hint: "他问天气/新闻/谁/多少钱这类外面的事时，她自己拼查询词去查；关掉就只有他说「搜一下」时才查",
                keywords: new[] { "自动", "判断", "搜索", "auto" }));

            Add(SwaetSettingsUi.Dropdown("搜索后端",
                () => SwaetSettingsUi.Config.WebSearchProvider, v => SwaetSettingsUi.Config.WebSearchProvider = v,
                providers,
                hint: "deepseek = 官方 V4.1 Flash 搜索（推荐，用上面的主 API Key，按次计费）· "
                      + "bing = 免 Key · tavily / bocha = AI 搜索（自带归纳）· serper = Google · exa = 语义 · custom = 自建",
                keywords: new[] { "provider", "后端", "搜索", "deepseek", "duckduckgo", "searx" }));

            Add(SwaetSettingsUi.TextBox("自定义接口地址",
                () => SwaetSettingsUi.Config.WebSearchEndpoint, v => SwaetSettingsUi.Config.WebSearchEndpoint = v,
                hint: "地址里用 {q} 代表查询词，例如 https://searx.example.com/search?format=json&q={q}",
                placeholder: "只在上面选了 custom 时用",
                keywords: new[] { "endpoint", "接口", "地址", "searx", "模板" }));

            Add(SwaetSettingsUi.TextBox("搜索 Key",
                () => SwaetSettingsUi.Config.WebSearchApiKey, v => SwaetSettingsUi.Config.WebSearchApiKey = v,
                hint: "deepseek 留空会自动用上面的主 API Key；tavily / bocha / serper / exa / custom 才需要单独填",
                placeholder: "deepseek 留空 = 用主 Key",
                keywords: new[] { "key", "密钥", "搜索", "token", "tavily", "bocha", "deepseek" }));

            Add(SwaetSettingsUi.Slider("最多用几条结果",
                () => SwaetSettingsUi.Config.WebSearchMaxResults, v => SwaetSettingsUi.Config.WebSearchMaxResults = (int)Math.Round(v),
                1, 8, 1,
                hint: "越多越占上下文；默认 5",
                keywords: new[] { "条数", "结果", "max", "上限" }));
        }
    }

    // ======================================================================
    //  AI 接口
    // ======================================================================

    public partial class SwaetAiSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "AI 接口";

        /// <summary>
        /// 下拉里的模型名。两个都是**各自分支的当前最新**：
        /// <c>deepseek-flash</c> = V4.1-Flash-1017（服务端自动升级）；
        /// <c>deepseek-v4-pro</c> = V4-Pro GA。退役老名字不再列出。
        /// 第三方模型名用下面的「自定义模型名」填。
        /// </summary>
        private static readonly string[] models =
        {
            SwaetModels.Latest,
            SwaetModels.Pro,
        };

        /// <summary>
        /// 思考强度的四个档位（用户 2026-10-23：「给我提供她的思考强度选项并在游戏中可以调整」）。
        /// ⚠️ 实测：DeepSeek 只认 thinking.type 的三档（disabled/adaptive/enabled），
        ///    别的"强度"字段（budget_tokens / effort / level / reasoning_effort）都被静默忽略；
        ///    所以「深入」= enabled + 自动放大 max_tokens（给思维链多留额度）。
        /// </summary>
        private static readonly string[] thinkingLevels = { "关闭", "自适应", "标准", "深入" };

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.TextBox("API Key",
                () => SwaetSettingsUi.Config.ApiKey, v => SwaetSettingsUi.Config.ApiKey = v,
                hint: "OpenAI 兼容接口的 Key",
                placeholder: "sk-...",
                keywords: new[] { "api", "key", "密钥", "deepseek", "token" }));

            Add(SwaetSettingsUi.TextBox("接口地址",
                () => SwaetSettingsUi.Config.ApiBaseUrl, v => SwaetSettingsUi.Config.ApiBaseUrl = v,
                hint: "要 OpenAI 格式的地址",
                keywords: new[] { "url", "api", "地址", "接口", "endpoint", "base" }));

            Add(SwaetSettingsUi.Dropdown("模型",
                () => SwaetSettingsUi.Config.Model, v => SwaetSettingsUi.Config.Model = v,
                models,
                hint: "两个都是最新分支：deepseek-flash = 最新 V4.1 Flash（推荐，自动升级）· v4-pro = 最新 V4 Pro（更贵更慢）；第三方用下面的自定义模型名",
                keywords: new[] { "model", "模型", "deepseek", "flash", "v4", "pro" }));

            Add(SwaetSettingsUi.TextBox("自定义模型名",
                () => SwaetSettingsUi.Config.CustomModel, v => SwaetSettingsUi.Config.CustomModel = v,
                hint: "只有第三方 OpenAI 兼容接口才需要填；官方 DeepSeek 固定用最新 flash，填了会覆盖上面的下拉",
                placeholder: "留空 = 用上面的最新 flash",
                keywords: new[] { "model", "模型", "自定义", "custom" }));

            Add(SwaetSettingsUi.Dropdown("思考强度（聊天与评价统一）",
                () => SwaetSettingsUi.Config.ThinkingLevel,
                v =>
                {
                    SwaetSettingsUi.Config.ThinkingLevel = v;
                    SwaetSettingsUi.Config.DisableThinking = v == "关闭";
                },
                thinkingLevels,
                hint: "聊天、打图评价、闸门重说、压缩记忆 **全都用这一档**（同一份配置，没有分开的设置）· 关闭=最快、温度才生效 · 自适应=服务端自己决定 · 标准=先想再说 · 深入=多留思考额度（更慢更贵）",
                keywords: new[] { "思考", "thinking", "reasoning", "速度", "强度", "深度", "聪明", "聊天", "评论", "评价" }));

            Add(SwaetSettingsUi.ReadOnly("当前实际使用（两条路共用）",
                () => $"{SwaetSettingsUi.Config.EffectiveModel} · 思考={SwaetSettingsUi.Config.ThinkingLevel}" +
                      $"（{SwaetSettingsUi.Config.ThinkingApiMode}，max_tokens={SwaetSettingsUi.Config.EffectiveMaxTokens}）" +
                      " · 聊天 / 打图评价 同一档" +
                      (SwaetSettingsUi.Config.ThinkingSupported ? "" : " · ⚠️ 这个接口地址不是 DeepSeek 官方，思考强度不生效"),
                hint: "发请求时真正用的模型名 / 思考档位（日志里每次请求都会标出是哪条路，核对用）",
                keywords: new[] { "模型", "model", "当前", "思考" }));

            Add(SwaetSettingsUi.Slider("回复温度（打图吐槽）",
                () => SwaetSettingsUi.Config.Temperature, v => SwaetSettingsUi.Config.Temperature = v,
                0, 2, 0.05, hint: "越高越跳脱",
                keywords: new[] { "temperature", "温度", "随机" }));

            Add(SwaetSettingsUi.Slider("回复温度（聊天）",
                () => SwaetSettingsUi.Config.ChatTemperature, v => SwaetSettingsUi.Config.ChatTemperature = v,
                0, 2, 0.05, hint: "聊天单独用这个",
                keywords: new[] { "temperature", "温度", "聊天", "chat" }));

            Add(SwaetSettingsUi.Slider("回复长度上限（token）",
                () => SwaetSettingsUi.Config.MaxTokens, v => SwaetSettingsUi.Config.MaxTokens = (int)v,
                50, 1000, 10, hint: "40 字 ≈ 60 token",
                format: "0",
                keywords: new[] { "token", "长度", "上限", "max" }));

            Add(SwaetSettingsUi.Button("测试接口（让她说一句）", () => SwaetPlugin.Instance.Brain?.Comment(new SwaetScene
                {
                    Type = "start", Song = "测试曲目", Stars = 5.5, Mode = "mania", Mods = "4K",
                }, force: true),
                keywords: new[] { "测试", "test", "接口" }));
        }
    }

    // ======================================================================
    //  直播弹幕（用户 2026-10-23 第 1 条：「隔段时间将直播的评论加入短期记忆」）
    // ======================================================================

    public partial class SwaetLiveSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "直播弹幕";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("把直播间弹幕定期写进短期记忆",
                () => SwaetSettingsUi.Config.LiveChatEnabled, v => SwaetSettingsUi.Config.LiveChatEnabled = v,
                hint: "开播时她能听到观众在说什么，之后聊天能顺口提到",
                keywords: new[] { "直播", "弹幕", "评论", "live", "哔哩哔哩", "直播姬" }));

            Add(SwaetSettingsUi.Checkbox("自动找直播软件和直播间号",
                () => SwaetSettingsUi.Config.LiveAutoDetect, v => SwaetSettingsUi.Config.LiveAutoDetect = v,
                hint: "从哔哩哔哩直播姬的日志里自动读出房间号",
                keywords: new[] { "直播", "自动", "房间号", "直播姬" }));

            Add(SwaetSettingsUi.TextBox("直播间号（0 = 自动）",
                () => SwaetSettingsUi.Config.LiveRoomId.ToString(),
                v => SwaetSettingsUi.Config.LiveRoomId = parseRoom(v),
                hint: "自动检测不准时手填，例如 32333579",
                placeholder: "0",
                keywords: new[] { "房间", "room", "直播间号" }));

            Add(SwaetSettingsUi.Slider("多久把弹幕汇进短期记忆（秒）",
                () => SwaetSettingsUi.Config.LiveFlushSeconds, v => SwaetSettingsUi.Config.LiveFlushSeconds = (int)v,
                30, 600, 30, hint: "攒一批再说，不会每条都记", format: "0",
                keywords: new[] { "直播", "间隔", "汇入", "秒" }));

            Add(SwaetSettingsUi.Slider("一次最多记几条弹幕",
                () => SwaetSettingsUi.Config.LiveMaxPerFlush, v => SwaetSettingsUi.Config.LiveMaxPerFlush = (int)v,
                1, 20, 1, hint: "太多会把她自己的对话挤掉", format: "0",
                keywords: new[] { "直播", "条数", "上限" }));

            Add(SwaetSettingsUi.ReadOnly("直播状态",
                () => SwaetLive.Instance.StatusText(SwaetSettingsUi.Config),
                hint: "直播软件 · 房间号 · 开播 · 待汇入",
                keywords: new[] { "直播", "状态" }));

            Add(SwaetSettingsUi.Button("立刻把攒着的弹幕汇入记忆",
                () => SwaetLive.Instance.FlushNow(SwaetPlugin.Instance.Memory, SwaetSettingsUi.Config),
                keywords: new[] { "直播", "立刻", "汇入" }));
        }

        /// <summary>把输入框里的东西变成房间号：只留数字，非数字 / 0 = 自动。</summary>
        private static int parseRoom(string s)
        {
            string digits = new((s ?? "").Where(char.IsDigit).ToArray());
            return int.TryParse(digits, out int v) && v > 0 ? v : 0;
        }
    }

    // ======================================================================
    //  人设与好感度
    // ======================================================================

    public partial class SwaetPersonaSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "人设与好感度";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.TextBox("额外人格设定",
                () => SwaetSettingsUi.Config.ExtraPersona, v => SwaetSettingsUi.Config.ExtraPersona = v,
                hint: "例：说话带点东北口音",
                placeholder: "例：说话带点东北口音",
                keywords: new[] { "persona", "人格", "口癖", "设定" }));

            Add(SwaetSettingsUi.ReadOnly("当前好感度",
                () =>
                {
                    int favor = SwaetSettingsUi.Config.Favor;
                    return $"{favor} / 1000 · 阶段「{Persona.TierName(favor)}」";
                },
                hint: $"摸头需要 {SwaetHeadPat.FavorRequired}：在她头上蹭一蹭",
                keywords: new[] { "好感度", "favor" }));

            Add(SwaetSettingsUi.Slider("好感度成长倍率",
                () => SwaetSettingsUi.Config.FavorMultiplier, v => SwaetSettingsUi.Config.FavorMultiplier = v,
                0, 3, 0.1, hint: "1 = 正常，3 = 飞快",
                format: "0.0",
                keywords: new[] { "好感度", "倍率", "成长" }));

            Add(SwaetSettingsUi.Button("好感度归零",
                () => { SwaetSettingsUi.Config.Favor = 0; SwaetSettingsUi.Apply(); SwaetSettingsUi.RefreshAll(); },
                danger: true,
                keywords: new[] { "好感度", "归零", "重置" }));
        }
    }

    // ======================================================================
    //  立绘外观
    // ======================================================================

    public partial class SwaetPetAppearanceSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "立绘外观";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Slider("立绘大小",
                () => SwaetSettingsUi.Config.PetScale, v => SwaetSettingsUi.Config.PetScale = v,
                0.1, 1.0, 0.01, hint: "占屏幕高度的比例",
                format: "0.00",
                keywords: new[] { "大小", "scale", "size", "缩放" }));

            Add(SwaetSettingsUi.Slider("立绘透明度",
                () => SwaetSettingsUi.Config.PetAlpha, v => SwaetSettingsUi.Config.PetAlpha = v,
                0.2, 1.0, 0.05, hint: "最低 0.2",
                format: "0.00",
                keywords: new[] { "透明", "alpha", "透明度" }));

            Add(SwaetSettingsUi.Checkbox("水平翻转立绘",
                () => SwaetSettingsUi.Config.PetFlipHorizontal, v => SwaetSettingsUi.Config.PetFlipHorizontal = v,
                hint: "放到右边时面朝中间",
                keywords: new[] { "翻转", "flip", "镜像", "朝向" }));

            Add(SwaetSettingsUi.Checkbox("说话时切换成 plstand_talk",
                () => SwaetSettingsUi.Config.TalkSprite, v => SwaetSettingsUi.Config.TalkSprite = v,
                keywords: new[] { "talk", "说话", "立绘" }));
        }
    }

    // ======================================================================
    //  气泡
    // ======================================================================

    public partial class SwaetBubbleSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "气泡";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("显示气泡",
                () => SwaetSettingsUi.Config.BubbleEnabled, v => SwaetSettingsUi.Config.BubbleEnabled = v,
                keywords: new[] { "气泡", "bubble", "显示" }));

            Add(SwaetSettingsUi.Checkbox("气泡跟随立绘",
                () => SwaetSettingsUi.Config.BubbleFollowPet, v => SwaetSettingsUi.Config.BubbleFollowPet = v,
                hint: "关掉则固定不动；开着也能用下面的微调挪开一点",
                keywords: new[] { "跟随", "follow", "气泡" }));

            Add(SwaetSettingsUi.Slider("气泡横向微调（像素）",
                () => SwaetSettingsUi.Config.BubbleOffsetX, v => SwaetSettingsUi.Config.BubbleOffsetX = v,
                -600, 600, 5, hint: "正数往右（也可以直接拖气泡）",
                format: "0",
                keywords: new[] { "气泡", "位置", "偏移", "微调", "横向", "左右", "x" }));

            Add(SwaetSettingsUi.Slider("气泡纵向微调（像素）",
                () => SwaetSettingsUi.Config.BubbleOffsetY, v => SwaetSettingsUi.Config.BubbleOffsetY = v,
                -600, 600, 5, hint: "正数往下，负数往上",
                format: "0",
                keywords: new[] { "气泡", "位置", "偏移", "微调", "纵向", "上下", "y" }));
            Add(SwaetSettingsUi.Button("重置气泡位置", danger: true, action: () =>
                {
                    var d = new SwaetConfig();
                    SwaetSettingsUi.Config.BubbleX = d.BubbleX;
                    SwaetSettingsUi.Config.BubbleY = d.BubbleY;
                    SwaetSettingsUi.Config.BubbleOffsetX = d.BubbleOffsetX;
                    SwaetSettingsUi.Config.BubbleOffsetY = d.BubbleOffsetY;
                    SwaetSettingsUi.Apply();
                },
                keywords: new[] { "气泡", "重置", "reset", "位置" }));

            Add(SwaetSettingsUi.Slider("气泡宽度",
                () => SwaetSettingsUi.Config.BubbleWidth, v => SwaetSettingsUi.Config.BubbleWidth = v,
                0.1, 0.9, 0.01, hint: "", format: "0.00",
                keywords: new[] { "宽度", "气泡", "width" }));

            Add(SwaetSettingsUi.Slider("气泡字号",
                () => SwaetSettingsUi.Config.BubbleFontSize, v => SwaetSettingsUi.Config.BubbleFontSize = v,
                12, 44, 1, format: "0",
                keywords: new[] { "字号", "字体", "font", "大小" }));

            Add(SwaetSettingsUi.Slider("气泡透明度",
                () => SwaetSettingsUi.Config.BubbleAlpha, v => SwaetSettingsUi.Config.BubbleAlpha = v,
                0.2, 1.0, 0.05, format: "0.00",
                keywords: new[] { "透明", "alpha", "气泡" }));

            Add(SwaetSettingsUi.Checkbox("打字机效果",
                () => SwaetSettingsUi.Config.Typewriter, v => SwaetSettingsUi.Config.Typewriter = v,
                hint: "关掉则整句直接显示",
                keywords: new[] { "打字机", "typewriter", "逐字" }));

            Add(SwaetSettingsUi.Slider("打字速度（毫秒/字）",
                () => SwaetSettingsUi.Config.TypeIntervalMs, v => SwaetSettingsUi.Config.TypeIntervalMs = (int)v,
                5, 150, 1, format: "0",
                keywords: new[] { "速度", "打字", "speed" }));

            Add(SwaetSettingsUi.Slider("停留时间（秒）",
                () => SwaetSettingsUi.Config.HoldSeconds, v => SwaetSettingsUi.Config.HoldSeconds = v,
                1, 30, 1, hint: "",
                format: "0",
                keywords: new[] { "停留", "hold", "时间" }));
        }
    }

    // ======================================================================
    //  打图吐槽
    // ======================================================================

    public partial class SwaetTriggerTimingSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "什么时候说话";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("开局说话",
                () => SwaetSettingsUi.Config.CommentOnStart, v => SwaetSettingsUi.Config.CommentOnStart = v,
                keywords: new[] { "开局", "start" }));

            Add(SwaetSettingsUi.Checkbox("结束时评价（在结算界面说）",
                () => SwaetSettingsUi.Config.CommentOnFinish, v => SwaetSettingsUi.Config.CommentOnFinish = v,
                hint: "留到成绩单出来再说",
                keywords: new[] { "结束", "finish", "评价", "结算" }));

            Add(SwaetSettingsUi.Checkbox("断连时吐槽",
                () => SwaetSettingsUi.Config.CommentOnComboBreak, v => SwaetSettingsUi.Config.CommentOnComboBreak = v,
                keywords: new[] { "断连", "break", "combo" }));

            Add(SwaetSettingsUi.Checkbox("miss 时吐槽",
                () => SwaetSettingsUi.Config.CommentOnMiss, v => SwaetSettingsUi.Config.CommentOnMiss = v,
                keywords: new[] { "miss", "失误" }));

            Add(SwaetSettingsUi.Checkbox("准度掉太多时说话",
                () => SwaetSettingsUi.Config.CommentOnAccDrop, v => SwaetSettingsUi.Config.CommentOnAccDrop = v,
                keywords: new[] { "准度", "acc", "accuracy" }));

            Add(SwaetSettingsUi.Checkbox("血量告急时紧张",
                () => SwaetSettingsUi.Config.CommentOnLowHp, v => SwaetSettingsUi.Config.CommentOnLowHp = v,
                keywords: new[] { "血量", "hp", "血" }));
        }
    }

    public partial class SwaetTriggerThrottleSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "节流与静音";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("静音：打图时完全不吐槽",
                () => SwaetSettingsUi.Config.MuteDuringGameplay, v => SwaetSettingsUi.Config.MuteDuringGameplay = v,
                hint: "聊天不受影响",
                keywords: new[] { "静音", "mute", "闭嘴", "安静" }));

            Add(SwaetSettingsUi.TextBox("连击里程碑（逗号分隔）",
                () => SwaetSettingsUi.Config.ComboMilestones, v => SwaetSettingsUi.Config.ComboMilestones = v,
                hint: "例：50,100,200,300,500",
                keywords: new[] { "连击", "里程碑", "combo", "milestone" }));

            Add(SwaetSettingsUi.Slider("两条评论最短间隔（秒）",
                () => SwaetSettingsUi.Config.CommentCooldownSeconds, v => SwaetSettingsUi.Config.CommentCooldownSeconds = v,
                0, 60, 1, hint: "0 = 不限",
                format: "0",
                keywords: new[] { "冷却", "间隔", "cooldown" }));

            Add(SwaetSettingsUi.Slider("每局最多评论几次",
                () => SwaetSettingsUi.Config.MaxCommentsPerPlay, v => SwaetSettingsUi.Config.MaxCommentsPerPlay = (int)v,
                0, 30, 1, hint: "0 = 不限，嫌话多就调小",
                format: "0",
                keywords: new[] { "次数", "上限", "最多", "limit" }));
        }
    }

    // ======================================================================
    //  语音播报
    // ======================================================================

    public partial class SwaetVoiceSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "语音播报";

        private static readonly string[] ttsModels = { "cosyvoice-v2", "cosyvoice-v1" };

        private static readonly string[] voices =
        {
            "longxiaochun_v2",
            "longxiaoxia_v2",
            "longyue_v2",
            "longanhuan",
        };

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("启用语音",
                () => SwaetSettingsUi.Config.TtsEnabled, v => SwaetSettingsUi.Config.TtsEnabled = v,
                hint: "阿里云 CosyVoice；要单独申请 Key，会产生费用",
                keywords: new[] { "语音", "tts", "voice", "开关", "cosyvoice", "阿里云" }));

            Add(SwaetSettingsUi.TextBox("语音 API Key",
                () => SwaetSettingsUi.Config.TtsApiKey, v => SwaetSettingsUi.Config.TtsApiKey = v,
                hint: "百炼的 Key（和 DeepSeek 不同）",
                placeholder: "sk-...",
                keywords: new[] { "语音", "key", "dashscope", "百炼" }));

            Add(SwaetSettingsUi.Dropdown("语音模型",
                () => SwaetSettingsUi.Config.TtsModel, v => SwaetSettingsUi.Config.TtsModel = v,
                ttsModels,
                keywords: new[] { "模型", "model", "cosyvoice" }));

            Add(SwaetSettingsUi.Dropdown("音色",
                () => SwaetSettingsUi.Config.TtsVoice, v => SwaetSettingsUi.Config.TtsVoice = v,
                voices,
                hint: "温柔 / 甜美 / 知性 / 元气",
                keywords: new[] { "音色", "voice", "声音" }));

            Add(SwaetSettingsUi.Slider("语音音量",
                () => SwaetSettingsUi.Config.TtsVolume, v => SwaetSettingsUi.Config.TtsVolume = (int)v,
                0, 100, 1, format: "0",
                keywords: new[] { "音量", "volume" }));

            Add(SwaetSettingsUi.Slider("语速",
                () => SwaetSettingsUi.Config.TtsRate, v => SwaetSettingsUi.Config.TtsRate = v,
                0.5, 2.0, 0.05, format: "0.00",
                keywords: new[] { "语速", "rate", "速度" }));

            Add(SwaetSettingsUi.Slider("音调",
                () => SwaetSettingsUi.Config.TtsPitch, v => SwaetSettingsUi.Config.TtsPitch = v,
                0.5, 2.0, 0.05, format: "0.00",
                keywords: new[] { "音调", "pitch" }));

            Add(SwaetSettingsUi.Checkbox("打图吐槽也念出来",
                () => SwaetSettingsUi.Config.CommentVoice, v => SwaetSettingsUi.Config.CommentVoice = v,
                hint: "关掉则只有气泡没声音",
                keywords: new[] { "语音", "吐槽", "打图" }));

            Add(SwaetSettingsUi.Checkbox("聊天时念出来",
                () => SwaetSettingsUi.Config.ChatVoice, v => SwaetSettingsUi.Config.ChatVoice = v,
                keywords: new[] { "语音", "聊天", "chat" }));

            Add(SwaetSettingsUi.Button("试听语音",
                () => SwaetPlugin.Instance.PetOverlay?.Tts?.Speak("主人，我是 swaet，能听见吗？"),
                keywords: new[] { "试听", "语音", "test" }));
        }
    }

    // ======================================================================
    //  段位
    // ======================================================================

    /// <summary>
    /// 「段位」。⚠️ 刻意**不写任何说明文字** —— 这两个值只影响她说话的分寸，
    /// 用户明确要求「不可出现在界面中的任何介绍、不可让玩家知道」。
    /// </summary>
    public partial class SwaetLevelSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "段位";

        private static readonly string[] rcOptions =
        {
            "未设置", "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "10",
            "alpha", "beta", "gamma", "delta", "epsilon",
        };

        private static readonly string[] lnOptions =
        {
            "未设置", "1", "2", "3", "4", "5", "6", "7", "8",
            "9", "10", "11", "12", "13", "14", "15", "16",
        };

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Dropdown("米段位（reform）",
                () => SwaetSettingsUi.Config.RcDan, v => SwaetSettingsUi.Config.RcDan = v,
                rcOptions, keywords: new[] { "段位", "dan", "reform", "rc", "米" }));

            Add(SwaetSettingsUi.Dropdown("LN 段位（1-16）",
                () => SwaetSettingsUi.Config.LnDan, v => SwaetSettingsUi.Config.LnDan = v,
                lnOptions, keywords: new[] { "段位", "dan", "ln", "面条" }));
        }
    }

    // ======================================================================
    //  调试
    // ======================================================================

    public partial class SwaetDebugSubsection : SettingsSubsection
    {
        protected override LocalisableString Header => "调试";

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(SwaetSettingsUi.Checkbox("挂载后自动念一句",
                () => SwaetSettingsUi.Config.DebugVoiceTest, v => SwaetSettingsUi.Config.DebugVoiceTest = v,
                hint: "只出声试一句语音，不会产生假的打图评论；跑一次就自动关掉",
                keywords: new[] { "调试", "自检", "语音" }));

            Add(SwaetSettingsUi.TextBox("自测：自动问一句",
                () => SwaetSettingsUi.Config.DebugAskText, v => SwaetSettingsUi.Config.DebugAskText = v,
                hint: "填一句要问的话（例如「这张图什么难度」）——配合下面两个开关，把这句话走一遍完整聊天链路，" +
                      "**只写日志、不出声、不进记忆**；跑一次就自动关掉。",
                keywords: new[] { "调试", "自测", "问句" }));

            Add(SwaetSettingsUi.Checkbox("…在启动后问一次",
                () => SwaetSettingsUi.Config.DebugAskAtStartup, v => SwaetSettingsUi.Config.DebugAskAtStartup = v,
                hint: "挂载 15 秒后自动问上面那句（用于验证「没算出来 / 不知道」这条链路）；跑一次自动关",
                keywords: new[] { "调试", "自测", "启动" }));

            Add(SwaetSettingsUi.Checkbox("…在选歌界面问一次",
                () => SwaetSettingsUi.Config.DebugAskOnSelect, v => SwaetSettingsUi.Config.DebugAskOnSelect = v,
                hint: "选歌界面第一张分析完成的图上自动问上面那句（用于验证难度回答 / 闸门）；跑一次自动关",
                keywords: new[] { "调试", "自测", "选歌" }));
        }
    }

    // ======================================================================
    //  控件工厂
    // ======================================================================

    /// <summary>
    /// 设置项工厂，全部按原版风格：<c>SettingsItemV2(Form控件)</c>。
    ///
    /// 所有控件都直接读写 <see cref="SwaetConfig"/>：改一下 → 立刻应用到立绘/气泡 +
    /// 400ms 防抖后落盘（拖滑块不会每帧写文件）。
    /// </summary>
    internal static class SwaetSettingsUi
    {
        private static readonly List<Action> refreshers = new();

        /// <summary>
        /// 每行之间留的竖直间距（像素）。
        ///
        /// 原版设置每行挨得比较紧，我们这边一屏有十几个分组、几十行，看着就「挤」（用户反馈）。
        /// 给每一行加一点下边距，整屏立刻透气 —— 单行看不出来，整屏差别很明显。
        /// </summary>
        private const float row_gap = 7;

        /// <summary>给一行设置加统一的下边距（按钮加双倍，动作之间更像一组一组）。</summary>
        private static SettingsItemV2 spaced(SettingsItemV2 item, float factor = 1)
        {
            item.Margin = new osu.Framework.Graphics.MarginPadding { Bottom = row_gap * factor };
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

        /// <summary>设置变了：立刻套用 + 防抖保存 + 刷新只读行。</summary>
        public static void Apply()
        {
            SwaetPlugin.Instance.Brain?.Reload();
            SwaetPlugin.Instance.NotifyConfigChanged();

            // ⚠️ 必须顺手刷一次只读行：它们（当前好感度 / 她的记忆 / 当前实际使用）
            //    只在面板 PopIn 时刷新的话，改了「模型」下拉之后那行会一直是旧值（实测踩到）。
            //    RefreshAll 内部有 updating 守卫，不会反过来再触发 Apply，所以不会递归。
            RefreshAll();
        }

        /// <summary>把 UI 的 Bindable 和配置字段接起来，并登记一个「重读配置」的回调。</summary>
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

        public static SettingsItemV2 Checkbox(string caption, Func<bool> get, Action<bool> set, string hint = "", string[]? keywords = null)
            => spaced(new SettingsItemV2(new FormCheckBox
            {
                Caption = caption,
                HintText = hint,
                Current = track(new BindableBool(get()), get, set),
            })
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });

        public static SettingsItemV2 TextBox(string caption, Func<string> get, Action<string> set,
                                             string hint = "", string placeholder = "", string[]? keywords = null)
            => spaced(new SettingsItemV2(new FormTextBox
            {
                Caption = caption,
                HintText = hint,
                PlaceholderText = placeholder,
                Current = track(new Bindable<string>(get() ?? ""), get, set),
            })
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });

        /// <summary>
        /// 下拉选择。<paramref name="options"/> 是预设项；
        /// **如果配置里当前是个不在预设里的自定义值，会把它也塞进列表**，
        /// 否则 osu.Framework 的 Dropdown 会把不认识的值重置成第一项（那样会悄悄改掉玩家的配置）。
        /// </summary>
        public static SettingsItemV2 Dropdown(string caption, Func<string> get, Action<string> set,
                                              string[] options, string hint = "", string[]? keywords = null)
        {
            string current = get() ?? "";

            var items = options.ToList();

            if (!string.IsNullOrWhiteSpace(current) && !items.Contains(current))
                items.Add(current);

            return spaced(new SettingsItemV2(new FormDropdown<string>
            {
                Caption = caption,
                HintText = hint,
                Items = items,
                Current = track(new Bindable<string>(current), get, set),
            })
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });
        }

        public static SettingsItemV2 Slider(string caption, Func<double> get, Action<double> set,
                                            double min, double max, double step,
                                            string hint = "", string format = "0.##", string[]? keywords = null)
        {
            var bindable = new BindableDouble(get())
            {
                MinValue = min,
                MaxValue = max,
                Precision = step,
            };

            return spaced(new SettingsItemV2(new FormSliderBar<double>
            {
                Caption = caption,
                HintText = hint,
                Current = track(bindable, get, set),
                TooltipFormat = v => v.ToString(format),
            })
            {
                Keywords = keywords ?? Array.Empty<string>(),
            });
        }

        /// <summary>
        /// 动作按钮 —— 用**原版自己的 <see cref="SettingsButton"/>**。
        ///
        /// ⚠️ 以前用的是裸 <c>FormButton</c>，会有两个毛病：
        ///   1. 颜色对不上原版（原版设置里的动作按钮用的是主题强调色，比如快捷键那个「重置」是粉的）
        ///   2. 它是「标题一行 + 按钮一行」两行结构，一个动作占两行，整屏看着又高又乱
        /// 原版按钮**只有一行、文字就在按钮里**，所以调用方只需要给一句话。
        /// </summary>
        public static SettingsButton Button(string text, Action action, bool danger = false, string[]? keywords = null)
        {
            // 危险动作（重置 / 清空 / 归零）用原版自带的 DangerousSettingsButton ——
            // 快捷键那栏的「重置本节里的所有键位设置」就是它，配色和交互完全一致。
            SettingsButton button = danger
                ? new DangerousSettingsButton { Text = text }
                : new SettingsButton { Text = text };

            button.RelativeSizeAxes = Axes.X;
            // 动作按钮上下各留一点：连着两个按钮时不会粘在一起（用户反馈整体太挤）
            button.Margin = new osu.Framework.Graphics.MarginPadding { Top = row_gap / 2, Bottom = row_gap };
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
        /// <summary>只读展示一行信息（比如当前好感度、快捷键说明）。</summary>
        public static SettingsItemV2 ReadOnly(string caption, Func<string> get, string hint = "", string[]? keywords = null)
            => spaced(new SettingsItemV2(new FormTextBox
            {
                Caption = caption,
                HintText = hint,
                ReadOnly = true,
                Current = track(new Bindable<string>(get() ?? ""), get, _ => { }),
            })
            {
                Keywords = keywords ?? Array.Empty<string>(),
                ShowRevertToDefaultButton = false,
            });
    }
}
