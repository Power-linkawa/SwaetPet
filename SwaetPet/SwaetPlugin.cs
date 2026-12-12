using System;
using System.Linq;
using osu.Framework.Platform;
using osu.Framework.Threading;
using osu.Game;
using osu.Game.Online;
using osu.Game.Online.API;
using osu.Game.Overlays;
using osu.Game.Rulesets;

namespace SwaetPet
{
    /// <summary>
    /// 插件大脑：负责在拿到 <see cref="OsuGame"/> 之后，把桌宠图层挂进游戏，并管理全局状态。
    /// 全局单例，只会初始化一次。
    /// </summary>
    public class SwaetPlugin
    {
        public static SwaetPlugin Instance { get; } = new SwaetPlugin();

        public SwaetConfig? Config { get; private set; }
        public OsuGame? Game { get; private set; }
        public Storage? Storage { get; private set; }

        public PetOverlay? PetOverlay { get; private set; }
        public SwaetBrain? Brain { get; private set; }
        public GameplayWatcher? Watcher { get; private set; }

        /// <summary>她主动搭话（选歌界面 / 日常）。</summary>
        public SwaetIdle? Idle { get; private set; }

        /// <summary>lazer 的设置浮层。swaet 的设置现在挂在它侧栏「游戏」下面的 swaet 一项里。</summary>
        public SettingsOverlay? SettingsOverlay { get; private set; }

        /// <summary>lazer 的本地账号统计服务（pp / 排名 / 准度…都在它那里）。</summary>
        public LocalUserStatisticsProvider? Statistics { get; private set; }

        public IAPIProvider? Api { get; private set; }

        /// <summary>lazer 的 realm 数据库（用来做旧快捷键的一次性迁移）。</summary>
        public osu.Game.Database.RealmAccess? Realm { get; private set; }

        /// <summary>lazer 自己的全局按键容器（Ctrl+Shift+S 被它绑给皮肤编辑器）。</summary>
        public osu.Game.Input.Bindings.GlobalActionContainer? GlobalActions { get; private set; }

        /// <summary>全局热键容器（默认 Ctrl+Shift+J，可在 lazer 按键设置里改）。</summary>
        public SwaetHotkeyContainer? Hotkeys { get; private set; }

        public bool Initialised { get; private set; }
        public bool Mounted { get; private set; }

        /// <summary>游戏已加载的模式列表（用来做误切模式保护）。</summary>
        public RulesetStore? RulesetStore { get; private set; }

        /// <summary>她的记忆（对话往来 + 长期笔记 + 主人账号画像）。</summary>
        public SwaetMemory? Memory { get; private set; }

        /// <summary>误切到 swaet 空壳模式时自动切回。</summary>
        public RulesetGuard? Guard { get; private set; }

        /// <summary>v0.5 主侧边栏。聊天、记录、设置入口都在这里。</summary>
        public SwaetSidebar? Sidebar { get; private set; }

        /// <summary>旧代码兼容：v0.5 起对话输入框就是主侧边栏。</summary>
        public SwaetSidebar? Chat => Sidebar;

        /// <summary>当前选中的模式（用来挑账号统计数据）。</summary>
        public RulesetInfo? CurrentRuleset { get; private set; }

        /// <summary>
        /// 正在谱面编辑器里吗？
        /// ⚠️ 立绘**绝不能**出现在编辑器界面，所有显示入口都要先看这个。
        /// </summary>
        public bool InEditor { get; private set; }

        // ==================== 初始化 ====================

        public void Initialise(OsuGame game, Storage storage, RulesetStore? rulesets = null,
                               SettingsOverlay? settingsOverlay = null,
                               LocalUserStatisticsProvider? statistics = null,
                               IAPIProvider? api = null,
                               RulesetInfo? currentRuleset = null,
                               osu.Game.Input.Bindings.GlobalActionContainer? globalActions = null,
                               osu.Game.Database.RealmAccess? realm = null)
        {
            if (Initialised)
                return;

            Initialised = true;
            Game = game;
            Storage = storage;
            RulesetStore = rulesets;
            SettingsOverlay = settingsOverlay;
            Statistics = statistics;
            Api = api;
            CurrentRuleset = currentRuleset;
            GlobalActions = globalActions;
            Realm = realm;

            try
            {
                Config = SwaetConfig.Load(storage);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "加载配置失败，改用默认配置");
                Config = new SwaetConfig();
            }

            // 游戏内对话定下的长期规矩（回答长短 / 主动开口 / 数据分寸 / 称呼 / 禁用词）。
            SwaetBehavior.Load(storage.GetFullPath("behavior.json"));

            // 对话反馈：好例子进运行时示例库，坏例子落成待补测试的清单。
            SwaetFeedback.Load(storage.GetFullPath("feedback.json"), storage.GetFullPath("feedback_bad.md"));

            // 记忆（对话 + 长期笔记 + 账号画像）
            SwaetMemory.MaxMessages = Math.Max(0, Config.MemoryRounds) * 2;
            Memory = SwaetMemory.Load(storage.GetFullPath("."));

            // ⚠️ 旧快捷键迁移不能在这里做：Initialise 是在图标的 BackgroundDependencyLoader
            //    （加载线程）里调用的，而 Realm 只允许在更新线程操作，会抛
            //    "Use getRealmInstance when performing realm operations from a non-update thread"。
            //    所以放到 TryMount()（更新线程）里做。

            // 订阅统计变化：lazer 登录后 / 我们主动拉取后，数据到了就刷新画像
            try
            {
                if (Statistics != null)
                    Statistics.StatisticsUpdated += _ => RefreshProfile();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "订阅账号统计失败（已忽略）");
            }

            // 缓存里没有就主动拉一次（真实数据是异步回来的，回来后会再走一次 RefreshProfile）
            RefreshProfile(allowFetch: true);

            // 挂载由图标的 Update() 触发（见 SwaetRuleset.SwaetIcon）：
            // 这样即使 lazer 回收了某个图标实例，其它存活的图标也会继续重试，不会丢挂载。
            SwaetLog.Log($"插件已注入，等待挂载（记忆 {Memory.History.Count} 条对话 / {Memory.Notes.Count} 条笔记）");
        }

        /// <summary>
        /// 刷新主人账号画像。
        ///
        /// <paramref name="allowFetch"/> = true 时，如果 <see cref="LocalUserStatisticsProvider"/>
        /// 缓存里还没有数据，就主动向服务器拉一次（数据回来后会触发 StatisticsUpdated 再刷新一遍）。
        ///
        /// ⚠️ 事件回调里**不能**再传 true，否则 fetch → 事件 → fetch 会变成无限循环。
        /// </summary>
        public void RefreshProfile(bool allowFetch = false)
        {
            try
            {
                string profile = PlayerProfile.Describe(
                    CurrentRuleset, Statistics, Api, RulesetStore,
                    onUpdated: text => applyProfile(text),
                    allowFetch: allowFetch);

                if (!string.IsNullOrWhiteSpace(profile))
                    applyProfile(profile);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "刷新账号画像失败（已忽略）");
            }
        }

        /// <summary>
        /// 账号画像有更新时：写进长期记忆，并留下一条「刚刚更新过」的痕迹，
        /// 这样下一次聊天她就会自然地带上主人的最新数据（而不是等玩家自己去问）。
        /// </summary>
        private void applyProfile(string text)
        {
            if (Memory == null || string.IsNullOrWhiteSpace(text))
                return;

            bool changed = Memory.Profile != text;
            SwaetMemory.SetProfile(Memory, text);

            if (!changed)
                return;

            Memory.ProfileUpdatedAt = DateTimeOffset.Now.ToUnixTimeMilliseconds();
            Memory.Save();

            SwaetLog.Log($"账号画像已更新，会带进接下来的对话：{text}");
            SwaetSettingsUi.RefreshAll();
        }

        /// <summary>
        /// 清理已废弃的动作绑定。
        ///
        /// 历史：ActionInt = 1 是「打开 / 关闭对话」。v0.5 起对话只从主侧边栏进，
        /// 不再占用按键，所以这里把 realm 里所有 ActionInt = 1 的记录删掉；
        /// 否则它们会一直躺在按键设置里，也会让容器多做一次无用匹配。
        /// </summary>
        private void migrateStaleChatBinding()
        {
            if (Realm == null)
            {
                SwaetLog.Warn("拿不到 RealmAccess，跳过旧快捷键迁移");
                return;
            }

            try
            {
                const int removedToggleChatAction = 1;

                var hits = Realm.Realm.All<osu.Game.Input.Bindings.RealmKeyBinding>()
                                .Where(b => b.RulesetName == "swaet" && b.ActionInt == removedToggleChatAction)
                                .ToList();

                if (hits.Count == 0)
                    return;

                Realm.Write(r =>
                {
                    foreach (var b in hits)
                        r.Remove(b);
                });

                SwaetLog.Log($"已清理 {hits.Count} 条废弃的对话快捷键（对话改成常驻 + 点她本人）");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "迁移旧快捷键失败（已忽略）");
            }
        }

        /// <summary>
        /// v0.5 只剩「打开 / 收起侧边栏」一个快捷键。把 v0.4 的立绘 / 静音 / 摸头，
        /// 以及 v0.5.40 的换装键（ActionInt=5）realm 记录删掉，
        /// 否则原生按键设置和历史记录里会留下无法触发的空动作。
        /// </summary>
        private void migrateRetiredHotkeys()
        {
            if (Realm == null)
                return;

            try
            {
                var retired = new[] { 2, 3, 4, 5 };

                var all = Realm.Realm.All<osu.Game.Input.Bindings.RealmKeyBinding>()
                               .Where(b => b.RulesetName == "swaet")
                               .ToList();

                // ⚠️ 不能在 Realm 查询里用数组.Contains（Realm 的 LINQ provider 不支持，
                //    会抛 NotSupportedException）。先 ToList() 再在内存里筛。
                var hits = all.Where(b => retired.Contains(b.ActionInt)).ToList();

                if (hits.Count == 0)
                    return;

                Realm.Write(r =>
                {
                    foreach (var b in hits)
                        r.Remove(b);
                });

                SwaetLog.Log($"已清理 {hits.Count} 条废弃快捷键（swaet 只剩打开侧边栏）");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "清理 v0.4 快捷键失败（已忽略）");
            }
        }

        /// <summary>
        /// 修复侧边栏快捷键的 realm 记录。v0.5 实测发现两种坏数据：
        ///   ① ToggleSettings 只有 Variant = int.MaxValue（编辑器变体）的一条 ——
        ///      原生「按键设置 → 玩法」按 Variant=0 查，查不到 → KeyBindingRow 是空的，
        ///      点一次聚焦、再点一次直接 NullReferenceException 崩游戏；
        ///   ② 同一动作有重复 / 旧 S / Ctrl+P 多条，第一条顶掉 J。
        ///
        /// 所以**每次启动**都保证：Action=0 只有一条，且 Variant=0（玩法变体）。
        /// 一次性 S→J 迁移仍由 SidebarHotkeyMigrated 控制，玩家之后自定义的键不会被改。
        /// </summary>
        private void migrateSidebarHotkey()
        {
            if (Realm == null || Config == null)
                return;

            try
            {
                var defaultCombination = new osu.Framework.Input.Bindings.KeyCombination(
                    osu.Framework.Input.Bindings.InputKey.Control,
                    osu.Framework.Input.Bindings.InputKey.Shift,
                    osu.Framework.Input.Bindings.InputKey.J);

                string newKey = defaultCombination.ToString();

                var rows = Realm.Realm.All<osu.Game.Input.Bindings.RealmKeyBinding>()
                                .Where(b => b.RulesetName == "swaet" && b.ActionInt == (int)SwaetAction.ToggleSettings)
                                .ToList();

                var gameplay = rows.Where(b => b.Variant == 0).ToList();
                var keep = gameplay.FirstOrDefault(b => b.KeyCombinationString == newKey) ?? gameplay.FirstOrDefault();
                bool firstMigration = !Config.SidebarHotkeyMigrated;
                int removed = 0;
                string variantsBefore = string.Join(",", rows.Select(b => b.Variant?.ToString() ?? "null"));

                bool needsFix = rows.Count != 1 || keep == null || rows.Any(b => b.Variant != 0)
                                || (firstMigration && (keep == null || keep.KeyCombinationString != newKey));

                if (!needsFix)
                    return;

                Realm.Write(r =>
                {
                    foreach (var b in rows)
                    {
                        if (ReferenceEquals(b, keep))
                            continue;

                        r.Remove(b);
                        removed++;
                    }

                    if (keep != null)
                    {
                        // 已有的玩法行保留；只有一次性迁移才把旧默认 S 改成 J。
                        if (firstMigration)
                            keep.KeyCombinationString = newKey;
                    }
                    else
                    {
                        r.Add(new osu.Game.Input.Bindings.RealmKeyBinding(SwaetAction.ToggleSettings,
                            defaultCombination, "swaet", 0));
                    }
                });

                Config.SidebarHotkeyMigrated = true;
                SaveConfigQuietly();

                SwaetLog.Log($"侧边栏快捷键已修正：Action=0 / Variant=0 只保留 1 条，清理 {removed} 条" +
                             $"（原记录变体={variantsBefore}）");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "迁移侧边栏快捷键失败（已忽略）");
            }
        }

        /// <summary>
        /// 保证每个动作在 realm 里都至少有一条记录。
        ///
        /// lazer 的 <c>insertDefaults</c> 只在启动时跑一次，而我们的迁移是在挂载时跑的 ——
        /// 如果迁移把某条记录删了（或者以前删过），那个动作在「按键设置」里就会显示成**空白**，
        /// 因为设置界面是直接读 realm 的。这里把缺的补上，用当前默认键。
        /// </summary>
        private void ensureHotkeyRows()
        {
            if (Realm == null)
                return;

            try
            {
                var existing = Realm.Realm.All<osu.Game.Input.Bindings.RealmKeyBinding>()
                                    .Where(b => b.RulesetName == "swaet")
                                    .ToList();

                var defaults = new SwaetRuleset().GetDefaultKeyBindings().ToList();

                var missing = defaults
                              .GroupBy(b => (int)b.Action)
                              .Where(g => existing.All(r => r.ActionInt != g.Key || r.Variant != 0))
                              .Select(g => g.First())
                              .ToList();

                if (missing.Count == 0)
                    return;

                Realm.Write(r =>
                {
                    foreach (var b in missing)
                        r.Add(new osu.Game.Input.Bindings.RealmKeyBinding(b.Action, b.KeyCombination, "swaet", 0));
                });

                SwaetLog.Log($"已补上 {missing.Count} 条缺失的默认快捷键记录");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "补齐默认快捷键失败（已忽略）");
            }
        }

        /// <summary>
        /// 清掉 realm 里**同一个动作 + 同一个组合键**的重复记录。
        ///
        /// 为什么要清：设置里的「快捷键」分组直接读 realm，一个动作有两条相同记录，
        /// 界面就会画成**两列一模一样的键**（用户截图反馈「有些多余了」）——
        /// 对照原版：原版一行只显示当前绑定的那几个键。
        /// 快捷键容器那边我自己按组合键去过重，所以功能一直正常，只有界面难看。
        ///
        /// ⚠️ 只删「动作和组合键都相同」的：同一个动作绑**不同**的键是合法的
        ///    （原版的「选择」就同时绑了 SPACE / ENTER / NUMPADENTER）。
        /// </summary>
        private void dedupeHotkeyRows()
        {
            if (Realm == null)
                return;

            try
            {
                var all = Realm.Realm.All<osu.Game.Input.Bindings.RealmKeyBinding>()
                               .Where(b => b.RulesetName == "swaet")
                               .ToList();

                // 先打一行诊断：哪个动作有几条记录（顺便能看出重复是从哪来的）
                foreach (var g in all.GroupBy(b => b.ActionInt).Where(g => g.Count() > 1))
                    SwaetLog.Log($"[诊断] 按键动作 {g.Key} 在 realm 里有 {g.Count()} 条记录：" +
                                 string.Join(" / ", g.Select(b => b.KeyCombinationString)));

                var dupes = all.GroupBy(b => (b.ActionInt, b.KeyCombinationString))
                               .Where(g => g.Count() > 1)
                               .SelectMany(g => g.Skip(1))
                               .ToList();

                if (dupes.Count == 0)
                    return;

                Realm.Write(r =>
                {
                    foreach (var b in dupes)
                        r.Remove(b);
                });

                SwaetLog.Log($"[按键] 清理了 {dupes.Count} 条重复记录（同一个动作两列一样的键），剩下 {all.Count - dupes.Count} 条");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "清理重复按键记录失败（已忽略）");
            }
        }

        /// <summary>
        /// realm 里的 <c>RulesetInfo.Name</c> 是**首次注册这个规则集时**写下的，
        /// 之后改 <see cref="SwaetRuleset.Description"/> 不会自动更新 —— 而设置侧栏那一项
        /// （「游戏」下面的 swaet）用的就是这个 Name，太长会被截断。
        /// 所以这里在更新线程上把旧名字改掉。
        /// </summary>
        private void migrateRulesetDisplayName()
        {
            const string wanted = "swaet 桌宠";

            if (Realm == null)
                return;

            try
            {
                var info = Realm.Realm.All<osu.Game.Rulesets.RulesetInfo>()
                                .FirstOrDefault(r => r.ShortName == "swaet");

                if (info == null)
                    return;

                if (info.Name == wanted)
                    return;

                string old = info.Name;
                Realm.Write(_ => info.Name = wanted);
                SwaetLog.Log($"已更新设置侧栏里的显示名：「{old}」→「{wanted}」");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "更新规则集显示名失败（已忽略，侧栏名字会保持旧的）");
            }
        }

        // ==================== 挂载 ====================

        /// <summary>在更新线程里把自己挂到游戏上；可以重复调用，挂上之后就是空操作。</summary>
        public void TryMount()
        {
            if (Mounted || Game == null || Config == null)
                return;

            Mounted = true;

            try
            {
                // 先把失效的旧快捷键清掉（必须在更新线程、且要在热键容器创建之前，
                // 这样容器查 realm 会查到 0 条、直接回落到新的默认键）
                migrateStaleChatBinding();
                migrateRetiredHotkeys();
                migrateSidebarHotkey();
                ensureHotkeyRows();
                dedupeHotkeyRows();
                migrateRulesetDisplayName();

                PetOverlay = new PetOverlay(Config) { Depth = float.MinValue };
                Game.Add(PetOverlay);
                SwaetLog.Log("立绘图层已挂载");

                Brain = new SwaetBrain(Config, Post);
                SwaetLog.Log($"AI 客户端就绪，API Key={(string.IsNullOrWhiteSpace(Config.ApiKey) ? "未填写" : "已填写")}");

                Watcher = new GameplayWatcher(Game);
                Game.Add(Watcher);
                SwaetLog.Log("游玩监视器已挂载");

                // 她主动开口的那部分：选歌界面评价选图/排行榜 + 日常闲聊
                Idle = new SwaetIdle();
                Game.Add(Idle);

                // 全局热键：走 lazer 自己的按键系统，可在「设置 → 按键设置 → swaet」里改键
                var swaetRuleset = findOwnRuleset();

                if (swaetRuleset != null)
                {
                    Hotkeys = new SwaetHotkeyContainer(swaetRuleset);
                    mountHotkeys(Hotkeys);
                    SwaetLog.Log("热键已注册（RealmKeyBinding，RulesetName=swaet）");
                }
                else
                {
                    SwaetLog.Warn("没在模式列表里找到 swaet，热键未注册");
                }

                // v0.5：一个粉色主侧边栏承载聊天 / 记录 / 二级设置。
                // 不再有屏幕底部的旧输入框，避免同一套对话出现两个入口。
                Sidebar = new SwaetSidebar(Config);
                Game.Add(Sidebar);
                SwaetLog.Log("v0.5 侧边栏已挂载");

                // 原生设置现在不再承载 swaet 的功能页，只保留侧边栏快捷键。
                // 打开 / 收起侧边栏由 SwaetSidebar 自己订阅原生设置状态做互斥。
                SwaetLog.Log("桌宠挂载完毕 ✓（设置入口：右侧标签 / Ctrl+Shift+J）");

                // 落一次盘：把这次版本新增的配置项写进 config.json，
                // 让配置文件总是带完整 schema（否则新加的项在文件里看不到、只能靠默认值）。
                SaveConfigQuietly();

                // 误切模式保护：点工具栏按钮边缘会真的切到 swaet 空壳模式（会卡在空选歌界面），
                // 这里一旦发现就立刻切回去并打开设置。
                Guard = new RulesetGuard(Game);
                SwaetLog.Log(Guard.Available ? "误切模式保护已启用" : "误切模式保护：未找到模式绑定（将在运行时重试）");

                // 调试用：挂载后试一次语音通路（**只出声试一句，不产生任何"打图评论"**）。
                //
                // ⚠️ 用户真机上被抓到的坑（v0.4.23 之后）：这里以前还会拿一条**假的成绩场景**
                //    去调 Brain.Comment()（标题里写着 SelfTest、200 连 / 98.70% / 2 miss），
                //    用来验证「AI 评论 → 气泡 → 语音」整条链路。结果就是**一开游戏她就评论
                //    "200 连 98.70 的 acc，还挂着两个 miss"**，而主人根本还没打图 ——
                //    看上去完全像她在胡编（用户第一个反馈就是这条）。
                //    现在这条路只留语音自检；评论链路的验证改成看日志里的 [场景 xxx]/[请求接口] 行。
                //    （测试里有一条源码级回归：这个文件不许再出现那句话。）
                if (Config.DebugVoiceTest)
                {
                    SwaetLog.Log("调试语音自检：只试一句语音（不会产生假的打图评论）");
                    PetOverlay.Tts?.Speak("语音自检：主人，能听见我说话吗？");

                    // 只跑一次：这个开关留在配置里会让**每次开机都冒一句话**，
                    // 用户会以为是她在乱说话 —— 跑完就自己关掉，并写清日志。
                    Config.DebugVoiceTest = false;
                    SaveConfigQuietly();
                    SwaetLog.Log("调试语音自检已自动关掉（下次开机不会再冒话；想再试请在设置里重新打开）");
                }

                // 自测钩子：启动后把一句话走一遍完整聊天链路（**只写日志**：不出声、不弹气泡、不写记忆）。
                // 为什么有它 —— 验证「问她难度她答得对不对」本来要在游戏里打字，而游戏内输入没法可靠自动模拟
                // （SDL raw input，见踩坑 79）。有了它，开发者改一下 config.json + 重启游戏就能拿到证据。
                if (Config.DebugAskAtStartup && !string.IsNullOrWhiteSpace(Config.DebugAskText))
                {
                    string ask = Config.DebugAskText;

                    SwaetLog.Log($"[自检] 已安排启动后自动问一句（15 秒后）：{ask}");

                    Config.DebugAskAtStartup = false;
                    SaveConfigQuietly();

                    // 延时用普通 Task（Drawable.Scheduler 是 protected，这里拿不到）；
                    // dry-run 只写日志、不碰 UI，所以从后台线程调 Chat 是安全的
                    // （Chat 内部要回 UI 的地方都走 post/Schedule）。
                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        await System.Threading.Tasks.Task.Delay(15_000).ConfigureAwait(false);

                        try
                        {
                            Brain?.Chat(ask, dryRun: true);
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, "[自检] 自动问句失败");
                        }
                    });
                }
            }
            catch (Exception e)
            {
                Mounted = false;
                SwaetLog.Error(e, "挂载桌宠图层失败");
            }
        }

        private RulesetInfo? findOwnRuleset()
        {
            try
            {
                return RulesetStore?.GetRuleset("swaet");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "查找 swaet 模式信息失败");
                return null;
            }
        }

        /// <summary>
        /// 挂热键容器。位置是这件事里最难缠的一环，实测结论（都是真机验证过的）：
        ///
        ///  1. 非位置输入队列 = 子控件遍历顺序的**倒序**，排在队列最前的优先
        ///     （第一个返回 true 的控件吃掉这次按键）。
        ///  2. osu.Framework 遍历子控件是**按 Depth 降序**（Depth 大的先遍历），
        ///     所以 Depth 越**小** → 越晚遍历 → 在输入队列里越靠前。
        ///  3. lazer 的 GlobalActionContainer 是 Prioritised 的，会把自己挪到
        ///     「遍历到它那一刻、列表的末尾」。所以要排在它前面，必须比它**更晚**被遍历：
        ///     挂在同一个父容器里 + Depth 比它更小。
        ///
        /// ⚠️ 还踩过两个坑：
        ///   • 挂到游戏根节点 + Depth=float.MaxValue → 掉到队列最末尾，完全抢不到键；
        ///   • 光位置对还不够，处理器必须声明 HandleNonPositionalInput => true，
        ///     否则 KeyBindingContainer 构建派发队列时不会把它放进去，匹配上了也没人接。
        ///
        /// 为什么非要抢在 GlobalActionContainer 前面：它把 **Ctrl 单独绑给了
        /// GlobalAction.HoldForHUD**，只要它在前，就会先吃掉 Ctrl 的按下事件，
        /// 我们容器的修饰键累积永远凑不齐组合键。
        /// v0.5 的侧边栏键已避开 Ctrl+Shift+S（皮肤编辑器）。
        /// </summary>
        private void mountHotkeys(SwaetHotkeyContainer hotkeys)
        {
            hotkeys.Depth = float.MinValue;

            if (GlobalActions?.Parent is osu.Framework.Graphics.Containers.Container<osu.Framework.Graphics.Drawable> parent)
            {
                try
                {
                    parent.Add(hotkeys);
                    SwaetLog.Log("热键容器已挂在 GlobalActionContainer 之后（输入队列里排在它前面）");
                    return;
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "挂到 GlobalActionContainer 旁边失败，退回挂到游戏根节点");
                }
            }

            Game!.Add(hotkeys);
        }

        // ==================== 运行时 ====================

        /// <summary>
        /// 把回调切回游戏更新线程（AI 请求与语音合成都在后台线程）。
        /// 优先用监视器的调度器：它是常驻且可见的；桌宠图层隐藏时 Alpha=0，
        /// 它的调度器不会处理任务（会把回调静默丢掉）。
        /// </summary>
        public void Post(Action action)
        {
            if (Watcher != null)
                Watcher.Post(action);
            else if (PetOverlay != null)
                PetOverlay.Post(action);
            else
                action();
        }

        /// <summary>延迟执行的 Post（用于防抖保存）。</summary>
        public static void PostDelayed(Action action, double delayMs)
        {
            if (Instance.Watcher != null)
                Instance.Watcher.PostDelayed(action, delayMs);
            else
                Instance.Post(action);
        }

        /// <summary>开关主侧边栏。v0.5 里它同时就是聊天窗口。</summary>
        public void ToggleChat() => Sidebar?.Toggle();

        /// <summary>
        /// 显示 / 隐藏她（对应设置里的「启用桌宠」总开关，会存盘）。
        /// </summary>
        public void TogglePet()
        {
            if (Config == null)
                return;

            Config.Enabled = !Config.Enabled;
            SaveConfigQuietly();
            PetOverlay?.ApplyConfig();

            SwaetLog.Log(Config.Enabled ? "立绘已开启" : "立绘已关闭");
            SwaetSettingsUi.RefreshAll();
        }

        /// <summary>静音开关：打开后打图不吐槽（聊天不受影响）。</summary>
        public void ToggleMute()
        {
            if (Config == null)
                return;

            Config.MuteDuringGameplay = !Config.MuteDuringGameplay;
            SaveConfigQuietly();

            SwaetLog.Log(Config.MuteDuringGameplay ? "已静音（打图不再吐槽）" : "已取消静音");
            SwaetSettingsUi.RefreshAll();
        }

        /// <summary>
        /// 摸摸头（移植自桌面版 <c>oc.py</c>）：好感度 ≥ 500 才摸得到，
        /// 摸到则好感 +15 并切害羞立绘；不够只会被冷淡拒绝。
        /// 触发方式：**鼠标停在她头部来回蹭**（和 oc.py 的 <c>check_head_stroke</c> 一致，
        /// 见 <c>PetOverlay.pollHeadStroke</c>），或者快捷键（默认 Ctrl+Shift+G）。
        /// </summary>
        public void HeadPat()
        {
            if (Config == null)
                return;

            var overlay = PetOverlay;

            if (overlay == null)
                return;

            bool accepted = Config.Favor >= SwaetHeadPat.FavorRequired;

            // 她得先露面才能被摸到（选歌界面她本来是不显示的）
            if (!InEditor)
                overlay.SetVisible(true);

            if (accepted)
            {
                Config.Favor = Math.Clamp(Config.Favor + SwaetHeadPat.FavorGain, 0, 1000);
                SaveConfigQuietly();

                // ⚠️ ShyDurationMs 是**毫秒**，而 ShowEmotion 的第二个参数是**秒** ——
                //    以前直接传进去，等于让她害羞 2200 秒（36 分钟），期间说话立绘全被压住。
                //    摸头要即时反馈，所以 delayMs 传 0（不等那 500ms 的说话延迟）。
                overlay.ShowEmotion("shy", SwaetHeadPat.ShyDurationMs / 1000.0, delayMs: 0);
                SwaetLog.Log($"摸摸头 → 好感度 {Config.Favor}（+{SwaetHeadPat.FavorGain}）");
                SwaetSettingsUi.RefreshAll();
            }
            else
            {
                SwaetLog.Log($"摸摸头被拒绝：好感度 {Config.Favor} < {SwaetHeadPat.FavorRequired}");
            }

            // ★ 台词实时生成（oc.py 那套固定台词只在接口失败时兜底）。
            //   情绪立绘上面已经立刻切了，所以哪怕她愣一秒也有即时反馈。
            headPatCount++;

            Brain?.Comment(new SwaetScene
            {
                Type = accepted ? "headpat" : "headpat_refuse",
                Count = headPatCount,
            }, force: true, interactive: true);
        }

        /// <summary>被摸了多少次（只用于让她说「今天第 N 次」）。</summary>
        private int headPatCount;

        /// <summary>
        /// 身体部位被摸（头 / 脸 / 肩 / 手臂 / 手 / 腰 / 大腿 / 小腿 / 脚）。
        ///
        /// ★ 2026-11-21（用户：「不要识别到关键词 / 事件就触发定式回答」「任何时候都要结合记忆」）：
        ///   以前这里**不走 AI**，用 <see cref="SwaetPetting"/> 的组合台词即时回应 ——
        ///   摸肩膀永远是「唔……那里酸酸的」，完全不管刚才在聊什么。
        ///   现在改成和摸头同一条 <see cref="SwaetBrain.Comment"/> 路径：
        ///   system 里有当前话题 / 长期记忆 / 最近对话，她按此刻的事现说一句；
        ///   那套组合台词只在接口失败时兜底。
        /// </summary>
        public void PetBodyPart(string partId)
        {
            if (Config == null)
                return;

            var zone = SwaetPetting.Get(partId);

            if (zone == null)
                return;

            var overlay = PetOverlay;

            if (overlay == null)
                return;

            bool accepted = Config.Favor >= zone.FavorRequired;

            if (accepted)
            {
                Config.Favor = Math.Clamp(Config.Favor + zone.FavorGain, 0, 1000);
                SaveConfigQuietly();
                overlay.ShowEmotion(zone.Emotion, 1.8, delayMs: 0);
                SwaetLog.Log($"摸「{zone.Name}」→ 好感度 {Config.Favor}（+{zone.FavorGain}）");
                overlay.RefreshOutfit();
                SwaetSettingsUi.RefreshAll();
            }
            else
            {
                overlay.ShowEmotion("angry", 1.2, delayMs: 0);
                SwaetLog.Log($"摸「{zone.Name}」被拒绝：好感度 {Config.Favor} < {zone.FavorRequired}");
            }

            petPartCount++;

            // 走 AI：和摸头同一条路径（Comment 自己会把这次被摸登记进短期记忆）。
            if (Brain != null)
            {
                Brain.Comment(new SwaetScene
                {
                    Type = accepted ? "pet" : "pet_refuse",
                    Part = zone.Name,
                    Count = petPartCount,
                    // 抚摸的 TTS 不该等模型回来再猜情绪：场景本身就知道该是 shy / angry。
                    Emotion = accepted ? zone.Emotion : "angry",
                }, force: true, interactive: true);

                return;
            }

            // 没有 Brain（极旧调用 / 初始化失败）才用组合台词兜底。
            string line = SwaetPetting.Line(zone, accepted, Config.Favor, DateTime.Now, overlay.CurrentOutfitId);

            if (overlay.Say(line) && Config.ChatVoice)
                overlay.Tts?.Speak(line, accepted ? zone.Emotion : "angry");

            Memory?.AddScene(Persona.BuildSceneRecord(new SwaetScene
            {
                Type = "pet",
                Part = zone.Name,
                Count = petPartCount,
            }));
        }

        /// <summary>被摸身体部位的次数（写进短期记忆，让她知道今天被摸了几次）。</summary>
        private int petPartCount;

        /// <summary>
        /// 快捷键循环装扮：v0.5.41 起已取消其它装扮，保留空实现只为兼容旧调用。
        /// </summary>
        public void CycleOutfit()
        {
        }

        /// <summary>
        /// 开关主侧边栏。保留旧方法名，避免旧调用方/测试找不到入口。
        /// 原生设置不再显示 swaet 功能页。
        /// </summary>
        public void ToggleSettings() => Sidebar?.Toggle();

        /// <summary>收起侧边栏，打开 osu! 原生「输入」设置（改唯一的侧边栏快捷键）。</summary>
        public void OpenNativeInputSettings()
        {
            try
            {
                Sidebar?.Close();

                if (SettingsOverlay == null)
                {
                    SwaetLog.Warn("拿不到 SettingsOverlay，打不开原生按键设置");
                    return;
                }

                SwaetLog.Log("打开 osu! 原生输入设置（只留侧边栏快捷键）");

                SchedulerAddDelayed(() =>
                {
                    try
                    {
                        SettingsOverlay.ShowAtControl<osu.Game.Overlays.Settings.Sections.InputSection>();
                    }
                    catch (Exception)
                    {
                        SettingsOverlay.Show();
                    }
                }, 260);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "打开原生按键设置失败（已忽略）");
            }
        }

        private void SchedulerAddDelayed(Action action, double delayMs)
        {
            // Watcher 是常驻图层，适合做延迟回调；没有就退回 Post。
            if (Watcher != null)
                Watcher.PostDelayed(action, delayMs);
            else
                Post(action);
        }

        /// <summary>设置改了：立刻生效 + 防抖保存（拖滑块不会每帧写文件）。</summary>
        public void NotifyConfigChanged()
        {
            PetOverlay?.ApplyConfig();
            Sidebar?.ApplyConfig();
            saveSoon();
        }

        private bool saveScheduled;

        private void saveSoon()
        {
            if (saveScheduled)
                return;

            saveScheduled = true;
            PostDelayed(() =>
            {
                saveScheduled = false;
                SaveConfigQuietly();
            }, 400);
        }

        public void SaveConfigQuietly()
        {
            try
            {
                Config?.Save(Storage!);
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, "保存配置失败");
            }
        }

        // ==================== 编辑器保护 ====================

        /// <summary>
        /// 由监视器在界面切换时调用：进出谱面编辑器时压制/恢复立绘。
        /// ⚠️ 立绘不能在编辑器里出现（实测踩到过）。
        /// </summary>
        public void SetEditorActive(bool active)
        {
            if (InEditor == active)
                return;

            InEditor = active;
            PetOverlay?.SetSuppressed(active);
            SwaetLog.Log(active ? "进入谱面编辑器：立绘已隐藏" : "离开谱面编辑器：立绘可恢复显示");
        }
    }
}
