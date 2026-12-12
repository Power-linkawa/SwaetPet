using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using osu.Framework.Platform;

namespace SwaetPet
{
    /// <summary>
    /// swaet 插件的全部可调参数。存成 JSON，放在 lazer 数据目录的 swaet/config.json。
    /// v0.5 起所有设置都在主侧边栏 → 二级设置侧边栏里改。
    /// </summary>
    public class SwaetConfig
    {
        // ================== 总开关 ==================
        /// <summary>插件总开关（关掉就完全隐身，也不发请求）</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>只在 osu!mania 里出现（其它模式不显示立绘，避免干扰）</summary>
        public bool OnlyMania { get; set; } = true;

        // ================== AI 接口 ==================
        /// <summary>API 地址（默认 DeepSeek 官方，可换成任何 OpenAI 兼容接口）</summary>
        public string ApiBaseUrl { get; set; } = "https://api.deepseek.com/chat/completions";

        /// <summary>用户的 API Key —— 填在这里就是了</summary>
        public string ApiKey { get; set; } = "";

        /// <summary>
        /// 模型名（设置里是下拉选择）。默认 <c>deepseek-flash</c> ——
        /// 官方从 2026-10-17 起用它指向最新的 **DeepSeek-V4.1-Flash-1017**；
        /// 官方接口下这个值会被强制成它（详见 <see cref="SwaetModels"/>）。
        /// </summary>
        public string Model { get; set; } = SwaetModels.Latest;

        /// <summary>
        /// 自定义模型名：**非空时覆盖上面的下拉选择**。
        /// 只用于第三方 OpenAI 兼容端点；官方 DeepSeek 请留空。
        /// </summary>
        public string CustomModel { get; set; } = "";

        /// <summary>这个地址是不是 DeepSeek 官方接口（官方接口固定用最新 flash）。</summary>
        [JsonIgnore]
        public bool IsOfficialDeepSeek => SwaetModels.IsOfficialEndpoint(ApiBaseUrl);

        /// <summary>
        /// 关闭思考模式。
        /// ⚠️ DeepSeek 现在的模型（deepseek-flash / deepseek-v4-pro）**默认开启思考**：
        /// 每次回答前先跑一段思维链 → 更慢更贵，而且**思考模式下 temperature 完全无效**
        /// （官方原话：不会报错但也没有效果）。桌宠要在一局图里高频插话，所以这里可以关掉。
        /// **默认 true**：实测「思考模式 + 回复长度上限 300」会返回**空正文**（思维链把 token 吃光了），
        /// 而关掉之后 deepseek-flash 只要 300ms 左右 —— 对一局图里高频插话的桌宠这才是对的默认。
        /// </summary>
        // ================== 思考强度（用户 2026-10-23：「给我提供她的思考强度选项并在游戏中可以调整」）==================

        /// <summary>
        /// 思考强度档位：<c>关闭</c> / <c>自适应</c> / <c>标准</c> / <c>深入</c>。
        ///
        /// ⚠️ 实测结论（2026-10-23，用真实 Key 打了 20 组请求）：DeepSeek 只认
        /// <c>thinking.type</c> 的**三个**值 —— <c>disabled</c> / <c>adaptive</c> / <c>enabled</c>；
        /// <c>budget_tokens</c> / <c>effort</c> / <c>level</c> / <c>reasoning_effort</c> 这些
        /// **全部被静默忽略**（思维链长度没有系统性变化），乱写 type 直接 422。
        /// 所以"强度"只能落在三档 + **给思维链留多少 token**（见 <see cref="EffectiveMaxTokens"/>）上。
        /// </summary>
        public string ThinkingLevel { get; set; } = "关闭";

        /// <summary>
        /// 老字段（v0.4.53 之前的「关闭思考模式」勾选框）。只用于读旧存档时迁移到
        /// <see cref="ThinkingLevel"/>，新版本不再使用它。
        /// </summary>
        public bool DisableThinking { get; set; } = true;

        /// <summary>档位 → 接口的 <c>thinking.type</c>。</summary>
        [JsonIgnore]
        public string ThinkingApiMode => ThinkingLevel switch
        {
            "自适应" => "adaptive",
            "标准" or "深入" => "enabled",
            _ => "disabled",
        };

        /// <summary>这一档要不要思考（关掉的时候温度才生效）。</summary>
        [JsonIgnore]
        public bool ThinkingOn => ThinkingApiMode != "disabled";

        /// <summary>
        /// 实际发出去的 <c>max_tokens</c>。
        ///
        /// ⚠️ 这不是"需求"，是**实测被逼出来的**：思考模式开着时，思维链和正文共用这个额度。
        /// 2026-10-23 用真接口复验（`SwaetTest.exe think`）：
        /// 关掉思考 → 1000ms、正常；自适应/标准用 300 token → **正文被挤成空/半句被截断**；
        /// 给到 480 才稳。<c>max_tokens=300 + 长人设</c> 时模型会先想 200+ token，正文就没地方了。
        /// 所以档位越高，额度按下面的下限自动补足（用户设置的「回复长度上限」仍作为**下限基准**）。
        /// </summary>
        [JsonIgnore]
        public int EffectiveMaxTokens => ThinkingLevel switch
        {
            "自适应" => Math.Max(MaxTokens, 500),
            "标准" => Math.Max(MaxTokens, 600),
            "深入" => Math.Clamp((int)Math.Round(MaxTokens * 1.6), 900, 2000),
            _ => MaxTokens,
        };

        /// <summary>
        /// 这个接口地址认不认 <c>thinking</c> 字段（只有 DeepSeek 官方认；
        /// 第三方 OpenAI 兼容端点发了可能直接 400，所以那边不发送、只记一行日志）。
        /// </summary>
        [JsonIgnore]
        public bool ThinkingSupported
            => (ApiBaseUrl ?? "").Contains("deepseek", StringComparison.OrdinalIgnoreCase);

        /// <summary>把老的勾选框迁移成档位；空值也在这里补上（读档 / 落盘都会调）。</summary>
        public void NormalizeThinking()
        {
            if (string.IsNullOrWhiteSpace(ThinkingLevel))
                ThinkingLevel = DisableThinking ? "关闭" : "标准";
        }

        /// <summary>
        /// 把老配置里的模型名迁到官方最新别名。
        /// 官方接口固定发 <c>deepseek-flash</c>；第三方接口保留用户填的名字。
        /// </summary>
        public void NormalizeModel()
        {
            if (!IsOfficialDeepSeek || !string.IsNullOrWhiteSpace(CustomModel))
                return;

            Model = SwaetModels.Resolve(Model, official: true);
        }

        /// <summary>
        /// 搜索后端迁移：老配置默认是 <c>bing</c>，这次把默认切到 DeepSeek 官方搜索。
        /// 只在用户没填搜索 Key、也没填自定义地址时迁移，避免覆盖他明确配好的后端。
        /// </summary>
        public void NormalizeWebSearch()
        {
            if (string.IsNullOrWhiteSpace(WebSearchProvider))
                WebSearchProvider = "deepseek";

            if (string.Equals(WebSearchProvider, "bing", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(WebSearchApiKey)
                && string.IsNullOrWhiteSpace(WebSearchEndpoint))
            {
                WebSearchProvider = "deepseek";
            }
        }

        /// <summary>实际发出去的模型名。</summary>
        public string EffectiveModel
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(CustomModel))
                    return CustomModel.Trim();

                return SwaetModels.Resolve(Model, IsOfficialDeepSeek);
            }
        }

        /// <summary>温度：越高越跳脱（打图吐槽用）</summary>
        public double Temperature { get; set; } = 1.3;

        /// <summary>温度：聊天时用（可以比吐槽更冷静/更黏人）</summary>
        public double ChatTemperature { get; set; } = 1.3;

        /// <summary>单次回复最大长度（token）</summary>
        public int MaxTokens { get; set; } = 300;

        /// <summary>请求超时（秒）</summary>
        public int TimeoutSeconds { get; set; } = 40;

        // ================== 联网搜索（用户 2026-10-04：「把真正的联网搜索接上」）==================

        /// <summary>
        /// 允许她联网查。关掉的话：他让她查、或她自己要求查（[[search: …]]），都会如实说"我这边没法上网"。
        /// </summary>
        public bool WebSearchEnabled { get; set; } = true;

        /// <summary>
        /// 搜索后端：<c>deepseek</c>（默认，DeepSeek 官方 Search API，用主 API Key）/
        /// <c>bing</c>（免 Key，实测可用）/ <c>duckduckgo</c>（免 Key，但这台机器上超时）/
        /// <c>tavily</c> / <c>bocha</c> / <c>serper</c> / <c>exa</c> / <c>custom</c>（自建 SearXNG 等）。
        /// </summary>
        public string WebSearchProvider { get; set; } = "deepseek";

        /// <summary>
        /// 搜索接口地址覆盖。留空时：deepseek 用官方 <c>https://api.deepseek.com/v1/tools/search</c>，
        /// custom 用下面的 <c>{q}</c> 模板。
        /// </summary>
        public string WebSearchEndpoint { get; set; } = "";

        /// <summary>
        /// 搜索 Key。deepseek 留空时自动用上面的主 <see cref="ApiKey"/>；
        /// tavily / bocha / serper / exa / custom 填自己的 Key。
        /// </summary>
        public string WebSearchApiKey { get; set; } = "";

        /// <summary>最多用几条结果（默认 5）。</summary>
        public int WebSearchMaxResults { get; set; } = 5;

        /// <summary>
        /// **自动联网**：从他的话里自己判断"这句要不要查网上"，然后自己拼查询词去查
        /// （用户 2026-10-04：「她不能根据我的话来检索网上适合的信息来回答吗」）。
        /// 关掉就只剩"他明说搜一下"和"她自己要求查"两条路。
        /// </summary>
        public bool WebSearchAuto { get; set; } = true;

        /// <summary>
        /// 她一轮对话里最多自己查几次（工具循环轮数，1~8）。
        /// 默认 4：够她搜一次、打开一页、再补搜一次；再多会明显变慢。
        /// </summary>
        public int AgentMaxToolRounds { get; set; } = 4;

        // ================== 直播（用户 2026-10-23 第 1 条）==================

        /// <summary>
        /// 把**直播间弹幕**定期写进短期记忆。
        ///
        /// 用户原话：「如果有直播的评论，隔段时间将直播的评论加入短期记忆」。
        /// 打开后她会自己去连本机直播软件（哔哩哔哩直播姬）那个直播间，把观众的发言攒一攒，
        /// 每 <see cref="LiveFlushSeconds"/> 秒拼成一条记忆 —— 之后聊天时她就能顺口提到。
        /// </summary>
        public bool LiveChatEnabled { get; set; } = true;

        /// <summary>自动找直播软件 / 直播间号（从直播姬的调试日志里捡）。关掉就只能用手填的房间号。</summary>
        public bool LiveAutoDetect { get; set; } = true;

        /// <summary>手填的直播间号（0 = 自动从直播姬日志里捡）。</summary>
        public int LiveRoomId { get; set; }

        /// <summary>多久把攒下的直播评论汇入一次短期记忆（秒，30~600）。</summary>
        public int LiveFlushSeconds { get; set; } = 180;

        /// <summary>一次最多把几条评论拼进一条记忆（1~20）。</summary>
        public int LiveMaxPerFlush { get; set; } = 8;

        // ================== 主动搭话 ==================
        /// <summary>
        /// 她在选歌界面露面时，时不时评价「当前选的图」和「这张图的排行榜（其他人的成绩）」。
        /// 她不显示的时候不会触发（所以想听就打开立绘常驻）。
        /// </summary>
        public bool CommentOnSongSelect { get; set; } = true;

        /// <summary>选歌界面多久说一句（秒）。0 = 不说。</summary>
        public int SongSelectIntervalSeconds { get; set; } = 75;

        /// <summary>没在打图时的日常闲聊（主菜单/选歌界面都可能冒一句）。</summary>
        public bool IdleChatter { get; set; } = true;

        /// <summary>日常闲聊间隔（秒）。0 = 不说。</summary>
        public int IdleIntervalSeconds { get; set; } = 180;

        /// <summary>
        /// 感知主人「在做什么」—— 读一下前台窗口标题（和 oc.py 一样）。
        /// 只读标题，不读窗口内容、不截屏。不想让她知道就关掉。
        /// </summary>
        public bool SenseForegroundWindow { get; set; } = true;

        /// <summary>
        /// 「读图」：时不时截一张**游戏画面**发给她，让她评价图里有用的信息
        /// （选的是什么图、曲绘长什么样、榜单/结算上的数字）。
        ///
        /// ⚠️ 需要**能识图的模型**：`deepseek-flash` 支持，`deepseek-v4-pro` 不支持。
        /// 默认关（要额外花图片 token，而且模型不支持时会直接报错）。
        /// </summary>
        public bool ReadScreen { get; set; } = false;

        /// <summary>「读图」间隔（秒）。0 = 不读。</summary>
        public int ReadScreenIntervalSeconds { get; set; } = 90;

        /// <summary>
        /// 实时感官（用户 2026-10-24：「让她能实时获取和玩家看见听见一样的信息并为她所用」）。
        ///
        /// 每 100ms 采一次**她此刻看得见 / 听得见**的东西 —— 现在在哪个界面、这一局打到第几秒、
        /// 游戏音乐在不在放、最近这几秒听到的判定音（命中 / 空响 / 断连音）——
        /// 拼成 system 里的【你此刻看见 / 听见的（实时）】那一块，聊天和评论都能用。
        ///
        /// ⚠️ 这里**不截图、不录音**：只是读游戏自己的状态（界面 / Track / 判定数据），
        ///    所以开着也不花额外的钱。真正的画面是 <see cref="LookInChat"/> 按需截的。
        /// </summary>
        public bool LiveSenses { get; set; } = true;

        /// <summary>
        /// 聊天时她可以**真的抬头看一眼**屏幕：他让她看（「你看看」「截图」…）或她自己打
        /// `[[look]]` 时，插件截一张现在的画面，跟着这次请求一起发出去。
        ///
        /// ⚠️ 需要**能识图的模型**（`deepseek-flash` 支持，`deepseek-v4-pro` 不支持）；
        ///    截图只在那一下发生，不是定时的，所以平时不花图片 token。
        /// </summary>
        public bool LookInChat { get; set; } = true;

        // ================== 立绘 ==================
        /// <summary>立绘缩放（相对屏幕高度的比例，0.25 = 占屏幕高度 25%）</summary>
        public double PetScale { get; set; } = 0.45;

        /// <summary>立绘位置：屏幕宽/高的百分比（0~1），(1,1) 是右下角</summary>
        public double PetX { get; set; } = 0.86;
        public double PetY { get; set; } = 0.70;

        /// <summary>允许拖动立绘（关掉就完全鼠标穿透）</summary>
        public bool AllowDrag { get; set; } = true;

        /// <summary>说话时切换成 plstand_talk 立绘</summary>
        public bool TalkSprite { get; set; } = true;

        /// <summary>立绘透明度（0.2~1）。给个下限，免得调成 0 之后她彻底看不见</summary>
        public double PetAlpha { get; set; } = 1.0;

        /// <summary>水平翻转立绘（把她放到右边时用得上）</summary>
        public bool PetFlipHorizontal { get; set; } = false;

        /// <summary>立绘常驻：任何界面都显示她（谱面编辑器除外）。关掉就只在打图时出现</summary>
        public bool PetAlwaysOn { get; set; } = false;

        /// <summary>
        /// v0.4 的「对话常驻」开关。v0.5 改成主侧边栏 + 二级设置侧边栏，
        /// 已经没有任何代码读它；字段留着只为旧 config.json 能正常反序列化。
        /// </summary>
        public bool ChatAlwaysOn { get; set; } = false;

        // ================== v0.5 侧边栏 ==================

        /// <summary>
        /// 侧边栏吸附方向：true = 屏幕右半屏，false = 左半屏。
        /// v0.5 不再允许自由移动 / 自由缩放：固定占据半屏宽、整屏高，只能左右吸附。
        /// </summary>
        public bool SidebarDockedRight { get; set; } = true;

        /// <summary>
        /// v0.5 一次性快捷键迁移标记：旧版 ToggleSettings 在 realm 里可能有多条
        /// （实测 98,265 和 1,3,92 同时存在，前者把 J 顶掉）。只清一次，之后玩家改键不再被覆盖。
        /// </summary>
        public bool SidebarHotkeyMigrated { get; set; }

        /// <summary>打图时隐藏立绘（只听声音 / 只留气泡）</summary>
        public bool HidePetDuringGameplay { get; set; } = false;

        // ================== 气泡 ==================
        public bool BubbleEnabled { get; set; } = true;

        /// <summary>气泡位置：屏幕宽/高的百分比</summary>
        public double BubbleX { get; set; } = 0.5;
        public double BubbleY { get; set; } = 0.12;

        /// <summary>气泡最大宽度（占屏幕宽度的比例）</summary>
        public double BubbleWidth { get; set; } = 0.34;

        /// <summary>气泡字号</summary>
        public double BubbleFontSize { get; set; } = 22;

        /// <summary>文字逐字显示间隔（毫秒/字）</summary>
        public int TypeIntervalMs { get; set; } = 35;

        /// <summary>最后一句停留多久后淡出（秒）</summary>
        public double HoldSeconds { get; set; } = 6.0;

        /// <summary>气泡是否跟着立绘走</summary>
        public bool BubbleFollowPet { get; set; } = false;

        /// <summary>
        /// 气泡位置微调：横向偏移（像素，正数往右）。
        ///
        /// **两种模式下都生效** —— 跟着立绘时可以拿它把气泡挪开一点（不然容易挡住她），
        /// 固定位置时拿它做最后的微调。设置里也有滑块，不用非得用鼠标拖。
        /// </summary>
        public double BubbleOffsetX { get; set; } = 0;

        /// <summary>气泡位置微调：纵向偏移（像素，正数往下）</summary>
        public double BubbleOffsetY { get; set; } = 0;

        /// <summary>气泡透明度（0.2~1）</summary>
        public double BubbleAlpha { get; set; } = 1.0;

        /// <summary>逐字打字机效果（关掉就一次性显示整句）</summary>
        public bool Typewriter { get; set; } = true;

        /// <summary>调试用：插件挂载后自动念一句，用来验证语音链路是否正常。</summary>
        public bool DebugVoiceTest { get; set; } = false;

        // ================== 自测钩子（调试用，跑一次自动关）==================
        //  为什么有这东西：验证「问她难度她答得对不对」本来要在游戏聊天框里打字，
        //  而**游戏内输入没法可靠地自动模拟**（SDL raw input，见踩坑 79）。
        //  有了这两个开关，开发者只要改 config.json + 重启游戏，就能在日志里拿到
        //  完整的「问 → 上下文 → 闸门 → 她说了什么」证据，**全程不用人打字**。
        //  ⚠️ 只走**聊天链路**、只写日志：**不弹气泡、不念语音、不写进记忆**
        //     （免得自测数据污染她的记忆，也不打扰玩家）。
        /// <summary>调试用：启动后自动把下面那句话走一遍聊天链路（跑一次自动关）。</summary>
        public bool DebugAskAtStartup { get; set; } = false;

        /// <summary>调试用：选歌界面**第一张分析完成的图**上自动问一句（跑一次自动关）。</summary>
        public bool DebugAskOnSelect { get; set; } = false;

        /// <summary>调试用：自动问的那句话。</summary>
        public string DebugAskText { get; set; } = "";

        // ================== 触发时机 ==================
        /// <summary>开局时说话</summary>
        public bool CommentOnStart { get; set; } = true;

        /// <summary>结束时评价</summary>
        public bool CommentOnFinish { get; set; } = true;

        /// <summary>连击里程碑（逗号分隔）</summary>
        public string ComboMilestones { get; set; } = "50,100,200,300,500";

        /// <summary>断连时吐槽</summary>
        public bool CommentOnComboBreak { get; set; } = true;

        /// <summary>miss 时吐槽（带冷却）</summary>
        public bool CommentOnMiss { get; set; } = true;

        /// <summary>acc 掉落时说话</summary>
        public bool CommentOnAccDrop { get; set; } = true;

        /// <summary>血量过低时紧张</summary>
        public bool CommentOnLowHp { get; set; } = true;

        /// <summary>两条评论之间至少间隔多久（秒），防止刷屏</summary>
        public double CommentCooldownSeconds { get; set; } = 12.0;

        /// <summary>静音：打图时完全不吐槽（聊天不受影响）</summary>
        public bool MuteDuringGameplay { get; set; } = false;

        /// <summary>每局最多评论几次（0 = 不限）</summary>
        public int MaxCommentsPerPlay { get; set; } = 0;

        /// <summary>
        /// 「安静一会儿」到什么时候（Unix 秒；0 / 过去时间 = 没在安静）。
        ///
        /// 主人可以直接跟她说「安静 10 分钟」「别说话了」，由 <see cref="SwaetBrain"/> 里的
        /// 指令解析写入这里。安静期间只停**她自己主动的评论**（打图/选歌/读图/日常），
        /// 主人主动找她说话、摸她头照旧有反应。
        /// </summary>
        public long QuietUntilUnix { get; set; }

        // ================== 玩家水平（只有工程内部用，界面上不解释） ==================

        /// <summary>
        /// 玩家自己的米（rice / reform）段位，例如 "3" / "alpha"；"未设置" = 不知道。
        /// ⚠️ 它只影响她说话的分寸（她自己知道就行，**不许让玩家看出机制**）。
        /// </summary>
        public string RcDan { get; set; } = "未设置";

        /// <summary>玩家自己的 LN 段位（4K LN Dan Courses 1~16）；"未设置" = 不知道。</summary>
        public string LnDan { get; set; } = "未设置";

        // ================== 记忆 ==================
        /// <summary>记住多少轮对话（1 轮 = 主人一句 + 她一句）</summary>
        public int MemoryRounds { get; set; } = 12;

        // ================== 好感度 ==================
        /// <summary>好感度成长倍率（0 = 不再涨/掉，1 = 正常）</summary>
        public double FavorMultiplier { get; set; } = 1.0;

        // ================== 成长 ==================
        /// <summary>
        /// 让她自己成长：定期回顾最近的日子、写成长日记、改自己的喜好和性子。
        /// （2026-11-22 用户：「可是我需要成长系统」）
        /// </summary>
        public bool GrowthEnabled { get; set; } = true;

        /// <summary>每隔几天梳理一次（1~30，默认 3 天；还要攒够对话才会真的开始）。</summary>
        public int GrowthIntervalDays { get; set; } = 3;

        // ================== 定期思考整理（2026-12-12 用户第 2 条）==================
        // 成长是「每几天回顾一次大事」，这里是「隔一两分钟自己发会儿呆」：
        // 触发短、每天有硬上限、后台最多两次。⚠️ 这几个只写进配置，暂时不加 UI。

        /// <summary>开不开定期思考整理（关掉就完全不发这类请求，也就完全不花 token）。</summary>
        public bool ReflectEnabled { get; set; } = true;

        /// <summary>前台每个本地自然日最多整理几次（硬上限）。</summary>
        public int ReflectForegroundDailyCap { get; set; } = 8;

        /// <summary>后台每个本地自然日最多整理几次（用户明确要求：后台最多两次）。</summary>
        public int ReflectBackgroundDailyCap { get; set; } = 2;

        /// <summary>两次整理之间的最小间隔（秒）：再急也不连着打接口。</summary>
        public int ReflectMinGapSeconds { get; set; } = 90;

        /// <summary>「安静这么久」算一次触发（秒）。</summary>
        public int ReflectQuietGapSeconds { get; set; } = 180;

        /// <summary>距上次整理又打了几局就触发（默认 2 局）。</summary>
        public int ReflectFinishEvery { get; set; } = 2;

        /// <summary>距上次整理又真聊了几句就触发（默认 6 句）。</summary>
        public int ReflectChatEvery { get; set; } = 6;

        /// <summary>距上次整理超过这么多分钟、且期间有材料就触发（默认 12 分钟）。</summary>
        public int ReflectStaleMinutes { get; set; } = 12;

        // ================== 人格 ==================
        /// <summary>额外的人格补充（在基础设定之后追加）</summary>
        public string ExtraPersona { get; set; } = "";

        // ================== 语音（阿里云 CosyVoice） ==================
        /// <summary>语音播报总开关（默认关，开了才会花钱调接口）</summary>
        public bool TtsEnabled { get; set; } = false;

        /// <summary>阿里云百炼 / DashScope 的 API Key（和 DeepSeek 的不是同一个）</summary>
        public string TtsApiKey { get; set; } = "";

        /// <summary>语音模型</summary>
        public string TtsModel { get; set; } = "cosyvoice-v2";

        /// <summary>音色。常用：longxiaochun_v2 温柔女声 / longxiaoxia_v2 甜美少女 / longyue_v2 知性女声 / longanhuan 欢脱元气女</summary>
        public string TtsVoice { get; set; } = "longxiaochun_v2";

        /// <summary>
        /// 语气标签前缀（2026-11-21 用户要求加「气音」）。
        ///
        /// qwen-audio-3.1 系列支持情感 / 风格标签，写在正文最前面即可：
        ///   [asmr]      ASMR 轻声、贴近麦克风（最像“气声”）
        ///   [whispers]  低声耳语
        ///   [sighing]   叹气（富语言标签，插在句子里）
        ///   [giggles] / [laughing] / [sighing] 等
        /// 留空 = 不加标签。标签不会念出来，也不进气泡文字，只影响合成。
        /// </summary>
        public string TtsStyleTag { get; set; } = "";

        /// <summary>
        /// 语气指令（2026-11-21 用户：「机械感有点强 / 加入情绪感」）。
        ///
        /// qwen-audio-3.1 支持用自然语言指令控制语气，例如「声音轻一点、软一点，带一点气音」。
        /// 这里写**基础语气**；具体每一句还会按她当时的表情再叠一句（见 SwaetTts 的 emotionInstruction）。
        /// 留空 = 只用表情那一句。
        /// </summary>
        public string TtsInstruction { get; set; } = "";

        /// <summary>
        /// 按逗号切段、并行合成（2026-11-21 用户要求「以逗号为分隔，同时生成语音，以便加快速度」）。
        ///
        /// ★ 2026-11-22 默认关掉：用户反馈「标点处停顿不合理」——按逗号切开后每段都是新的一句，
        ///   句调会重置，段间再固定插 150ms，听起来是「断」而不是「停」。
        ///   整句一次请求，标点交给模型自己处理，实测停顿 380/330/280ms，更像人。
        ///   长句仍然可以打开这个开关换速度。
        /// </summary>
        public bool TtsSplitByComma { get; set; } = false;

        /// <summary>最多切成几段并行（1~4）。段数越多越快，但语气衔接会碎一点。</summary>
        public int TtsMaxSegments { get; set; } = 3;

        /// <summary>音量 0~100</summary>
        public int TtsVolume { get; set; } = 70;

        /// <summary>语速 0.5~2.0。⚠️ 只要不是 1.0，接口会走另一条时间伸缩通道，pitch 会被忽略 —— 想降调就保持 1.0。</summary>
        public double TtsRate { get; set; } = 1.0;

        /// <summary>
        /// 音调 0.5~2.0。
        /// qwen-audio 的 pitch 是连时长一起缩放的：0.90 会降 10% 音高、句子长 20%~30%。
        /// 2026-11-22 用户先要「更夹」定 1.08，同一天又改回「1.03」——只抬 3%，句子长 ~3%，
        /// 听感比原声高一点但不发尖。再往上（1.10+）会更像小孩/卡通。
        /// </summary>
        public double TtsPitch { get; set; } = 1.03;

        /// <summary>
        /// 气声 0~100（2026-11-22 用户：「更多一点气音」）。
        ///
        /// 实测 qwen-audio 的 instruction / [asmr] 标签改不动音色（谱平坦度 0.2305 → 0.2323），
        /// 所以气声由 <see cref="SwaetVoiceFx"/> 本地合成：1.8~7kHz 噪声跟着人声包络混进去。
        /// 0 = 关；55 ≈ 噪声比人声低 25dB，明显能听出来；100 是上限（约 -20dB），再多就像电流声。
        /// </summary>
        public int TtsBreath { get; set; } = 55;

        /// <summary>
        /// 播放前做一次很轻的暖声 EQ（削 3.2kHz 的尖、补一点 180Hz、压一点 6.5kHz）。
        /// 只影响听感，不改音量；接口返回的不是 16bit wav 时自动跳过。
        /// </summary>
        public bool TtsSoften { get; set; } = true;

        /// <summary>打图吐槽也用语音念出来</summary>
        public bool CommentVoice { get; set; } = true;

        /// <summary>聊天时也用语音念出来</summary>
        public bool ChatVoice { get; set; } = true;

        /// <summary>好感度（0~1000），影响说话风格</summary>
        public int Favor { get; set; } = 200;

        /// <summary>
        /// 他给她定的「永久规矩」（2026-11-22 用户：「可以通过言语规范她什么词该说/不该说，
        /// 什么时候该做什么，且可以永久持续，她可以自行决定是否遵守」）。
        ///
        /// 由 <see cref="SwaetRules"/> 读写；存这里而不是 config 之外，是为了跟设置一起走、
        /// 也方便他直接删。她拒绝的规矩也会留着（Active=false, Refused=true）。
        /// </summary>
        public List<SwaetRule> Rules { get; set; } = new();

        /// <summary>
        /// 装扮：auto = 按时间 / 好感自动换；也可以强制指定已解锁的装扮。
        /// 没解锁的装扮会被 <see cref="SwaetOutfits.Pick"/> 自动忽略。
        /// </summary>
        public string OutfitOverride { get; set; } = SwaetOutfits.Auto;

        [JsonIgnore]
        public double PetScaleClamped => Math.Clamp(PetScale, 0.05, 1.5);

        // ================== 存取 ==================

        private static readonly JsonSerializerOptions jsonOptions = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static string configPath => Path.Combine("swaet", "config.json");

        public static SwaetConfig Load(Storage storage)
        {
            try
            {
                using var stream = storage.GetStream(configPath, FileAccess.Read, FileMode.Open);
                if (stream != null)
                {
                    var cfg = JsonSerializer.Deserialize<SwaetConfig>(stream, jsonOptions);
                    if (cfg != null)
                    {
                        // 老存档里没有 ThinkingLevel → 按原来的「关闭思考模式」勾选框迁移
                        cfg.NormalizeThinking();

                        string oldModel = cfg.Model;
                        string oldSearch = cfg.WebSearchProvider;

                        cfg.NormalizeModel();
                        cfg.NormalizeWebSearch();

                        if (!string.Equals(oldModel, cfg.Model, StringComparison.Ordinal))
                            SwaetLog.Log($"[模型] 老配置「{oldModel}」→ 官方最新「{cfg.Model}」（DeepSeek 官方别名会自动升级）");

                        if (!string.Equals(oldSearch, cfg.WebSearchProvider, StringComparison.OrdinalIgnoreCase))
                            SwaetLog.Log($"[搜索] 默认搜索后端「{oldSearch}」→「{cfg.WebSearchProvider}」（DeepSeek 官方搜索）");

                        SwaetLog.Log($"配置已加载（模型={cfg.EffectiveModel}，思考强度={cfg.ThinkingLevel}）");
                        return cfg;
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Log($"读取配置失败（将使用默认值）: {e.Message}");
            }

            var fresh = new SwaetConfig();
            fresh.Save(storage);
            return fresh;
        }

        public void Save(Storage storage)
        {
            try
            {
                NormalizeThinking();
                NormalizeModel();
                NormalizeWebSearch();
                using var stream = storage.GetStream(configPath, FileAccess.Write, FileMode.Create);
                JsonSerializer.Serialize(stream, this, jsonOptions);
                SwaetLog.Log("配置已保存");
            }
            catch (Exception e)
            {
                SwaetLog.Log($"保存配置失败: {e.Message}");
            }
        }

        public List<int> ParseComboMilestones()
        {
            var list = new List<int>();
            foreach (var part in (ComboMilestones ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part.Trim(), out int v) && v > 0)
                    list.Add(v);
            }
            list.Sort();
            return list;
        }
    }
}
