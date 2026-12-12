# AGENTS.md

本文件是给 coding agent 的仓库级规则。**保持短、稳定、只写现状和硬约束。**
历史变化看 git / `docs/history/`，不要默认读进来。

## 项目

- osu!lazer ruleset 插件，把桌宠 `swaet` 挂在游戏画面上。
- 目标框架：`net10.0`；引用 `ppy.osu.Game 2026.916.0` / `ppy.osu.Framework 2026.914.0`。
- `AssemblyName` 必须是 `osu.Game.Rulesets.SwaetPet`，否则 lazer 不加载。
- 插件是「伪 ruleset + 游戏内覆盖层」，不是独立程序。

## 构建

```powershell
dotnet build .\SwaetPet\SwaetPet.csproj -c Release
```

产物：

```text
SwaetPet\bin\Release\net10.0\osu.Game.Rulesets.SwaetPet.dll
```

安装/替换 DLL 前必须**完全退出 osu!lazer**；文件被占用时无法覆盖。

## 测试

自定义测试台，不是 xUnit：

```powershell
dotnet build .\测试\SwaetTest.csproj -c Debug
.\测试\bin\Debug\net10.0\SwaetTest.exe
```

- 无参数跑完整逻辑测试；当前基线 **1039 / 1039**。
- 也支持 `prompt` / `sim` / `human` / `quality` / `chat` / `agent` / `live` / `think` / `map` 等调试入口（见 `测试/TestMain.cs`）。
- `agent "问题"` 不启动游戏，直接跑她自己的工具循环（真实模型 + 真实搜索 + 网页）。
- 改行为/预算/提示词时，必须补或改对应 `Check(...)`，并跑完整测试。
- 不要把它改成 xUnit；现有测试台和输出格式是本仓库的约定。

## 目录

```text
SwaetPet/                 插件源码
  Assets/                 立绘（嵌入 DLL）
测试/                     自定义测试台
docs/history/             历史记录：CHANGELOG、旧任务、踩坑
README.md                 现状：安装 / 功能 / 构建 / 测试
说明.md                   使用与设置说明（按需查）
AGENTS.md                 本文件
发布说明模板.md            发布包 README 模板
```

## 文档规则

- **现状文档**只写现在是什么、怎么用、怎么构建；不要追加“某版本修了什么”。
- **历史记录**放 `docs/history/`，由 git / release 记录。
- 不要把 `docs/history/`、`CHANGELOG`、旧任务文档默认注入模型上下文。
- 需要细节时按需读单个文件，不要整目录全读。
- 新增/移动文档后，更新 `README.md` 和本文件的路径。

## 行为/数据约束

- 她的数据来源必须是**本地可验证**的：游戏状态、谱面分析、记忆、明确检索结果。
- 信息检索是**她自己决定**的：`SwaetAgent` 工具循环（`search` / `fetch` / `info`），不要改回“插件先按关键词搜好、再把 canned 结果塞给她”。
- 本地账号 / 谱库 / 当前图 / 曲库是**素材**，不是预先写好的答案；正常路径由模型读资料后自己组织，代码模板只做接口失败兜底。
- 问难度/分段/键型时，数据必须来自 `MapDifficulty` / `ChartSegments` / `GameplayWatcher`，不许模型自己编。
- 分段键型的**英文名 / 分支名**必须来自 `PatternDiff`（ManiaMapAnalyser/ManiaLiveDan 同一套）；
  中文映射和「这段难在哪」在 `PatternNames`。不要手写一套新的分类法，也不要让模型自己判键型。
- 段位：整图档位按「段星 − 整图星」平移（`ChartSegments.segmentDanLabel`），面 / HB 段不查米表；
  不许拿段星直接查 4K 表，也不许把段位说成整图档位。
- 一个键都没判定时 `ScoreProcessor` 会给 `acc 100 / 0 连`（假数据）：`SwaetScene.HasJudged` 为 false 时
  **不许**把 acc / 连击写进 prompt、不许触发段落 / 键型段评论（`GameplayWatcher` / `Persona` 都有闸门）。
- 热身（`SwaetWarmup`）只影响说话分寸；没热身完时，就算图低于他自报水平，也不许拿水平压他。
- 心情名只能两个字（`SwaetMood.NameOf`：不悦/恼火/盛怒…）；侧边栏胶囊显示**当前心情**，
  下面那行仍然是「好感度 X / 1000」，条是好感度 —— 不要再把好感数字删掉。
- 心情要能说出**为什么**（`SwaetMood.Bump(kind, amount, cause)` 记原因，`Describe()` 只给最主要 1~2 个挂「因为…」）；
  半衰期 4 分钟、正向事件会反向压低相反心情（`SuppressRatio`），但每一步都必须有因果，**不许掷骰子改心情**。
  平静是底噪：`CalmCap = 0.58`，`Dominant()` 里 ×0.55，不能让它把真实情绪抢成「从容」。
- 心情差可以更挑，极差时小概率拒绝评价结算（`SwaetMood.TryRefuse`，12% + 30 分钟冷却）；不许改数据。
- 定期思考整理（`SwaetReflect`）是**非说话**的后台整理：前台每天最多 8 次、**osu! 在后台每天最多 2 次**，
  最小间隔 90 秒；触发靠打完 2 局 / 聊 6 句 / 安静 3 分钟 / 12 分钟陈旧，不是固定 30 分钟。
  它的 `[memory]` 只进候选区，同一条在两次整理里都出现才提升进 `Notes`；**不许直接写 LongTerm**，
  材料里**不许带心情分数**（`MoodText()` 不带数字），解析后要过长度 / 套话 / 相似度闸门（防模板化）。
- 账号 pp/排名只来自本地登录账号的 `PlayerProfile`；不许说“只看得到屏幕/摸不着账号”。
- 打图进度用 `GameplayClockContainer.CurrentTime`，**不要用 `player.Time`**（那是进程时间）。
- 自动评论有每局预算；结算是例外，必须保留。
- 自由立绘的鼠标判定必须走 `SwaetHitMask`（`PetOverlay.Contains` / `HitPet`）：用 PNG alpha 缩成的 96×96 网格，**不许改回整张 2048 透明图的矩形**，否则会挡住游戏里的点击。
- 打图评价只留**一个主要信息 + 一个态度**，长度上限：结算 50 字、其它 35 字、开局 40 字；判断类（开局 / 段落 / 准度回升 / 结算）开思考，事件类不开（见 `SwaetTokenBudget.Comment`）。
- 打图评价里**不许出现比喻 / 解说词**（「连得挺顺 / 跟节拍 / 手散了 / 白攒了 / 没热开」），由 `SwaetToneGate.FindCliche` 兜底；要改词表先跑测试。
- 十档好感度（`Persona.stages`）决定语气 / 亲密 / 拒绝；部位抚摸门槛在 `SwaetPetting.zones`、摸头在 `SwaetHeadPat.FavorRequired`，不要绕过它们。
- 聊天按信息量分配 `max_tokens`；数据问题 900、账号 600（思考会吃正文，别压太低），普通闲聊 120~380。
- 记忆分层：`History` 是最近原话；更早靠当前话题、重要旧话、长期记忆、滚动摘要、上下文账本。不要让“省 token”误删这些层。
- 搜索默认关闭：只有外部事实 / 他明确要求才自动查；不要恢复「通用问题兜底」或按「为什么/最近」这类词硬判。

## 面板认知

- `SwaetPanelFacts.BuildPromptBlock` 是**她自己的侧边栏**说明（不是 osu 谱面卡片，也不是难度面版）：
  分区、按钮、当前版本 / 在线胶囊 / 心情 / 播放器状态，作为 `add("你的面板", …, 91, false)` 进 `BuildMemoryBlock`。
- 面板还没挂上（`Instance.Config` / `Sidebar` 为空）时必须返回空串，不许让她编。
- **不许在块里写好感度数字 / 门槛**；也**不许写权重、阈值、记忆块**这类机制词（`SwaetMetaGate` 会打回）。
- 版本号只有一个来源 `SwaetPanelFacts.Version`；顶栏胶囊写成 `"v" + SwaetPanelFacts.Version`，`SwaetPet.csproj` 同步。
- 问面板时才带「设置七类」的详细说明（`LooksLikePanelQuestion`），平时只带一行分区 + 当前值，别每轮烧预算。

## 立绘约束

- 原始状态文件名固定：`plstand` / `plstand_talk` / `plangry` / `plgrabbed` / `pllaugh` / `plsad` / `plshock` / `plshy` / `plsleep` / `plwatching`；`PetOverlay` 按这些名字取图。
- **v0.5.42 起立绘就是站直、双手叉腰那一套原图**（= v0.5.40 的基础立绘，11 张 PNG 逐字节一致，含 `plblink_face`）；睡衣 / 水手服 / 开衫 / 毛衣等装扮已取消，不要再加回 `plnight_*` / `plsailor_*` / `plcardigan_*` / `plcasual_*`。
- **只做站姿**（用户 2026-12-12）：可以有叉腰 / 得意 / 装乖等站姿，不要做坐姿 / 躺姿 / 趴桌。
  - 默认 `hip`（一手叉腰）沿用原图，文件名 `plstand`、`plshy`…
  - `proud`（得意叉腰、身体微前倾、单腿承重）：`plproud_stand / talk / angry / laugh / shock`。
  - `coy`（装乖背手、歪头、膝盖并拢）：`plcoy_stand / talk / shy / laugh`。
  - **每个姿势只画适合它的表情**；没画的状态由 `SwaetPoses.Supports` 判 false，`applyEmotion` 切到
    `PickForEmotion` 给的姿势或默认 hip，不许硬套。睡觉 / 被抓 / 扒边只有默认身体。
  - **三套姿势必须都会出现**（用户 2026-12-12）：「只按心情挑」会卡在同一个姿势（心情长期害羞 /
    平静就永远一套）。`TickPose` 每两分钟一次：心情有明显偏向用心情那套；没有偏向、或偏向的正好是
    当前这套，就 `SwaetPoses.NextInCycle` 按「叉腰 → 得意 → 装乖」轮换。
  - `TickPose` **不能要求自由立绘可见**：侧边栏展开时 `WantedVisible=false`，否则开着侧边栏永远不换姿势。
- **不要再重画站姿**：v0.5.35~v0.5.38 那套「手臂垂在身侧」的重画版已经被用户否掉；v0.5.42 之后
  原图站姿也不要重画。新姿势（proud / coy）是用户 2026-12-12 明确要求用生图**重画整副身体**，
  和「不要重画原图站姿」不冲突；不要用程序变形（用户已否掉叉腿那套）。
- 新姿势的表情：生图各出一张「只换五官」的图，再用 `工具/合成表情.py` 把脸椭圆贴回同一副身体；
  **身体像素必须用 base**，避免切表情时身体抖。
- 白边清理是硬要求（用户 2026-12-12）：「手肘、呆毛、头发边缘的白边要扣干净」。
  生图白底先用 `工具/立绘抠图.py`（全分辨率泛洪 + 只切细白边、保住白袜子 + 预乘缩放 + 边缘取内部色），
再用 `工具/修边线.py` 把轮廓外残留的白点并进深色轮廓线（只加粗外轮廓 1px，别碰眼睛/眉毛）。
  手肘内侧/身后被围住的白洞用 `工具/清理白洞.py`；改图后必须重新量这些区域。
- `plblink_face` 在原图里是**全透明**图层（原作者没给闭眼帧），所以眨眼层现在是空操作；要做眨眼必须另找同一套的闭眼帧，不要自己画。
- 每张必须是 **2048×2048 RGBA 透明底**；同一姿势的表情必须共用**同一副身体**，只换头部（脸 / 发型/五官），身体像素不动，这样切表情时身体不会跳。
- **保留原图头部左上的汗滴装饰**；这是用户明确要求保留的识别点，不要删。
- 换表情用 `transitionSprite` 淡入叠层，常态用呼吸 / 浮动 / 眨眼；不要退回整只硬切。
- 背景必须透明，不能带白底 / 地面阴影 / 桌沿残片（偷看状态的“扒边”除外）。
- **抚摸判定要跟着姿势走**：`SwaetPetting.HitHip / HitProud / HitCoy` 各一套坐标；侧边栏还要过
  `SwaetHitMask`（透明的手肘内侧、两腿之间不能摸到空气）。改立绘后必须重新量 alpha 边界并同时改判定区。
- 改立绘后必须重新编译 DLL（资源是嵌入的），并在游戏里实际看一眼；不要只改 PNG 就当完成。


## 互动约束

- 不再有换装门槛 / 夜间换装 / `Ctrl+Shift+O`；`SwaetOutfits` 只返回原始立绘，旧装扮 id 仅用于兼容旧配置。
- 抚摸判定必须防误触：同一部位累计位移 + 至少 1 次反向 + 持续 380ms + 全局 3.5s / 同部位 7s 冷却；头部门槛 0.72 个立绘高度（好感不够时 ×1.35、要求多 1 次反向）。不要退回“鼠标划过就触发”。
- **自由立绘和侧边栏全身立绘共用同一套 `SwaetPetting.HitTest` 与状态机**；侧边栏不能只做摸头。
- **被摸反应必须走 `SwaetBrain.Comment`（带当前话题 / 长期记忆 / 最近对话）**，按此刻的事现说；`SwaetPetting` 的台词池只做接口失败兜底。不要改回“关键词 / 事件 → 固定台词池”的定式回答。
- **打图评价最多提一个数字**，不许把 acc / 连 / miss / FC 挨个念一遍；**不许说“你能收 / 该收 / 平时该收 / 收歌”**及其变体（他明确禁止催收），代码兜底见 `SwaetToneGate`。
- **所有真正说出口的台词都必须进 `SwaetMemory.Transcript`**（`PetOverlay.Say` 里统一记录）；侧边栏历史只认这份记录，不能只弹气泡不写内存。连续 3 秒内同内容的 assistant 台词要自动去重，避免气泡 + Brain 各写一次。

## 代码约定

- C# / net10.0；注释用中文，写“为什么”而不是复述代码。
- 不新增外部依赖，除非确有必要并说明。
- 改 lazer 内部成员时优先用现有的反射辅助（`GameplayWatcher.ReadMember`），并加 try/catch。
- UI 线程/更新线程不要做网络请求；网络走后台，回更新线程再改 UI。
- 不要提交：`config.json`、`memory.json`、API Key、日志、`发布/`、测试截图、构建产物。
- 不要为了让测试过而伪造数据；测试断言应指向真实行为或源码约束。

## 发布

```powershell
# 需要时临时放开执行策略
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
.\打包发布.ps1
```

- `打包发布.ps1` 会编译 Release、抹掉 DLL 里的本机路径、做隐私自检。
- 发布包在 `发布/`（gitignore，不提交）。
- GitHub Release 资产：`SwaetPet-vX.Y.Z.zip` + `osu.Game.Rulesets.SwaetPet.dll`。
- 版本号同时改 `SwaetPet/SwaetPet.csproj` 和侧边栏版本 pill。
