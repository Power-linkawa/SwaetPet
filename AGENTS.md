# AGENTS.md

本文件是给 coding agent 的仓库级规则：只写现状、构建 / 测试、硬约束。
历史变化看 git / `docs/history/`；为什么这么设计，优先看代码注释和对应文件。

## 项目

- osu!lazer ruleset 插件，把桌宠 `swaet` 挂在游戏画面上；形态是「伪 ruleset + 游戏内覆盖层」，不是独立程序。
- 目标框架 `net10.0`；直接引用 `ppy.osu.Game 2026.916.0`（`ppy.osu.Framework` 由它传递，不要再单独列版本）。
- `AssemblyName` 必须是 `osu.Game.Rulesets.SwaetPet`，否则 lazer 不加载。
- 版本号：`SwaetPet/SwaetPet.csproj` 的 `<Version>` 与 `SwaetPanelFacts.Version` 同步；侧边栏版本胶囊读后者，不要再写死第二处。

## 构建

```powershell
dotnet build .\SwaetPet\SwaetPet.csproj -c Release
```

产物：

```text
SwaetPet\bin\Release\net10.0\osu.Game.Rulesets.SwaetPet.dll
```

替换 DLL 前必须完全退出 osu!lazer；文件被占用时无法覆盖。

## 测试

自定义测试台，不是 xUnit：

```powershell
dotnet build .\测试\SwaetTest.csproj -c Debug
.\测试\bin\Debug\net10.0\SwaetTest.exe
```

- 无参数跑完整逻辑测试；当前基线 **1073 / 1073**。
- 调试入口：`prompt` / `sim` / `human` / `quality` / `chat` / `agent` / `live` / `think` / `map`（见 `测试/TestMain.cs`）。
- `agent "问题"` 不启动游戏，直接跑她自己的工具循环（真实模型 + 真实搜索 + 网页）。
- 改行为 / 预算 / 提示词时，必须补或改对应 `Check(...)`，并跑完整测试。
- 不要改成 xUnit；现有测试台和输出格式是本仓库的约定。

## 目录

```text
SwaetPet/                 插件源码
  Assets/                 立绘（编译时嵌入 DLL）
  Defaults/voice.md       共用说话规范（嵌入 DLL）
测试/                     自定义测试台
  sunny_ref/              难度算法参考数据
工具/                     立绘处理脚本：抠图 / 合成表情 / 清白洞 / 修裙边 / 修汗滴 / 修边线
docs/                     README 预览图、历史记录
README.md                 给玩家的说明：是什么 / 安装 / 功能 / 下载
说明.md                   用户手册：每个设置项、排错
AGENTS.md                 本文件
发布说明模板.md            发布包 README 模板
```

## 文档规则

- 现状文档只写现在是什么、怎么用、怎么构建；不要追加“某版本修了什么”。
- 历史记录放 `docs/history/`；不要把 `CHANGELOG`、旧任务文档默认注入模型上下文。
- 需要细节时按需读单个文件，不要整目录全读。
- 新增 / 移动文档后，更新 `README.md` 和本文件的路径。
- `docs/preview.png` 是 README 要用的图，**要提交**；`测试/_v0*.png` 是本机截图，不提交。

## 行为 / 数据约束

- 数据来源必须本地可验证：游戏状态、谱面分析、记忆、明确检索结果。
- 检索由她自己决定：`SwaetAgent` 工具循环（`search` / `fetch` / `info`），不要改回“插件先按关键词搜好、再塞 canned 结果”。
- 本地账号 / 谱库 / 当前图 / 曲库是素材，不是预先写好的答案；代码模板只做接口失败兜底。
- 问难度 / 分段 / 键型时，数据必须来自 `MapDifficulty` / `ChartSegments` / `GameplayWatcher`，不许模型自己编。
- 问「这段什么键型」只给**这一段**的键型 + 一句判断（`DescribeNow` / `PatternNames.DemandOf`），
  不解释键型是什么、不报 rework / 段星 / NPS / 百分比；数字只在明确问难度 / 星数时走 `DescribeDetailed`。
  出口由 `SwaetRemarkGate.DumpsNumbers` 兜底。
- 干净局（miss ≤ 1 / acc 高）走 `aim`「抓准」场景：评的是**下一段区域键型**（`DescribeUpcoming`），
  不是「双押 / 三押 / 纵连」这种没指向的词；`SwaetMind.Salience("aim")` 比普通 `pattern` 高。
- 说话出口不许带括号：`SwaetVoiceGate.StripBrackets` + `PetOverlay.Say` 兜底；提示词也写死。
- 少解释：`SwaetToneGate.FindExplanation` 抓「也就是说 / 指的是 / 相当于 / 原因是」这类科普句；
  风格示例统一经 `SwaetVoiceGate.StripBrackets`，不许再教括号。
- 休息段：`ChartSegments.Segment.IsRest`（6 秒起；6~10 秒要求段星 ≤0.55 且密度 ≤5；
  ≥10 秒 ≤0.65 且 ≤6）；有休息段时 `GameplayWatcher` 走 `rest` 场景，约 18 秒一次机会、偏日常；
  普通打图日常 100 秒。
- 说话概率在 `SwaetMind`：基础 `0.10 + want×0.95`；今天说满 100 句才 ×0.7（以前 40 句就 ×0.5）。
- 接口 5xx（含 522）在 `DeepSeekClient` 等 1 秒重试一次；4xx 不重试。
- 分段键型的英文名 / 分支名必须来自 `PatternDiff`；中文映射和“这段难在哪”在 `PatternNames`，不要手写新分类法。
- 段位：整图档位按「段星 − 整图星」平移（`ChartSegments.segmentDanLabel`），面 / HB 段不查米表；
  不许拿段星直接查 4K 表，也不许把段位说成整图档位。
- 一个键都没判定时 `ScoreProcessor` 会给 `acc 100 / 0 连`（假数据）：`SwaetScene.HasJudged` 为 false 时
  不许把 acc / 连击写进 prompt，也不许触发段落 / 键型段评论。
- 热身（`SwaetWarmup`）只影响说话分寸；没热身完时，就算图低于他自报水平，也不许拿水平压他。
- 心情名只能两个字（`SwaetMood.NameOf`）；侧边栏胶囊显示当前心情，下面那行仍是「好感度 X / 1000」，
  条是好感度——不要把好感数字删掉。
- 心情必须能说出为什么（`SwaetMood.Bump(kind, amount, cause)` 记原因，`Describe()` 只给最主要的 1~2 个挂「因为…」）；
  半衰期 4 分钟，正向事件会压低相反心情，但每一步都要有因果，不许掷骰子改心情。
- 平静是底噪：`CalmCap = 0.58`，`Dominant()` 里 ×0.55，不能让它把真实情绪抢成「从容」。
- 心情极差时小概率拒绝评价结算（`SwaetMood.TryRefuse`，12% + 30 分钟冷却）；只拒绝评价，不改数据。
- 定期思考整理（`SwaetReflect`）是非说话的后台整理：前台每天最多 8 次、osu! 在后台每天最多 2 次，
  最小间隔 90 秒；触发靠打完 2 局 / 聊 6 句 / 安静 3 分钟 / 12 分钟陈旧，不是固定 30 分钟。
  它的 `[memory]` 只进候选区，同一条在两次整理里都出现才提升进 `Notes`；不许直接写 LongTerm，
  材料里不许带心情分数，解析后要过长度 / 套话 / 相似度闸门。
- 账号 pp/排名只来自本地登录账号的 `PlayerProfile`；不许说“只看得到屏幕 / 摸不着账号”。
- 打图进度用 `GameplayClockContainer.CurrentTime`，不要用 `player.Time`。
- 自动评论有每局预算；结算是例外，必须保留。
- 打图评价只留一个主要信息 + 一个态度；长度上限：结算 50 字、其它 35 字、开局 40 字；
  判断类（开局 / 段落 / 准度回升 / 结算）开思考，事件类不开。
- 打图评价不许用比喻 / 解说词（「连得挺顺 / 跟节拍 / 手散了 / 白攒了 / 没热开」），由 `SwaetToneGate.FindCliche` 兜底。
- 打图评价最多提一个数字，不许把 acc / 连 / miss / FC 挨个念；不许说“你能收 / 该收 / 平时该收 / 收歌”（他明确禁止催收）。
- 十档好感度（`Persona.stages`）决定语气 / 亲密 / 拒绝；部位抚摸门槛在 `SwaetPetting.zones`、摸头在 `SwaetHeadPat.FavorRequired`，不要绕过。
- 聊天按信息量分配 `max_tokens`：数据问题 900、账号 600，普通闲聊 120~380。
- 记忆分层：`History` 是最近原话；更早靠当前话题、重要旧话、长期记忆、滚动摘要、上下文账本，不要为省 token 误删。
- 搜索默认关闭：只有外部事实 / 他明确要求才自动查，不要恢复“通用问题兜底”或按“为什么 / 最近”这类词硬判。

## 面板认知

- `SwaetPanelFacts.BuildPromptBlock` 是她自己的侧边栏说明（不是 osu 谱面卡片，也不是难度面板）：
  分区、按钮、当前版本 / 在线胶囊 / 心情 / 播放器状态。
- 只在真聊天（`BuildMemoryBlock` 的 `currentText` 非空）里 `add("你的面板", …, 91, false)`；
  打图评论不带，避免评论突然提面板。
- 面板还没挂上（`Instance.Config` / `Sidebar` 为空）时必须返回空串，不许让她编。
- 不许在块里写好感度数字 / 门槛；也不许写权重、阈值、记忆块这类机制词（`SwaetMetaGate` 会打回）。
- 问到面板关键词时才带「设置七类」的详细说明（`LooksLikePanelQuestion`），平时只带一行分区 + 当前值，别每轮烧预算。

## 立绘约束

- 状态文件名固定：`plstand` / `plstand_talk` / `plangry` / `plgrabbed` / `pllaugh` / `plsad` / `plshock` / `plshy` / `plsleep` / `plwatching`。
- 只做站姿，三套：默认 `hip`（原图一手叉腰）、`proud`（双手叉腰、微前倾、单腿承重）、`coy`（背手、歪头、膝盖并拢）。
  不做坐姿 / 躺姿 / 趴桌，也不要用程序变形。
- 每个姿势只画适合它的表情：`SwaetPoses.Supports` 为 false 时，`applyEmotion` 用 `PickForEmotion` 切到合适姿势或默认 hip；
  睡觉 / 被抓 / 扒边只有默认身体。
- 三套姿势必须都会出现：`TickPose` 每 120 秒一次，`SwaetPoses.PickForIdle(当前, 上一套, 心情挑的那套)` 选：
  心情有偏向且不撞当前 / 上一套就用心情套；否则按「叉腰 → 得意 → 装乖」轮换。
  `TickPose` 不能要求自由立绘可见（侧边栏展开时 `WantedVisible=false`，否则永远不换）。
- 新姿势的表情：生图各出一张「只换五官」的图，再用 `工具/合成表情.py` 把脸椭圆贴回同一副身体；身体像素必须用 base。
- 白边是硬要求：生图白底先用 `工具/立绘抠图.py`（全分辨率泛洪、只切细白边、保住白袜子、预乘缩放、边缘取内部色），
  再用 `工具/修边线.py` 把轮廓外残留白点并进深色轮廓线（只加粗外轮廓 1px，别碰眼睛 / 眉毛）；
  手肘内侧 / 身后被围住的白洞用 `工具/清理白洞.py`。改图后必须重新量判定区。
- 每张必须是 2048×2048 RGBA 透明底；同一姿势的表情共用同一副身体，只换头部，切表情时身体不能跳。
- 保留原图头部左上的汗滴装饰（识别点，不要删）；汗滴要是蓝色，不要黄色。
- 换表情用 `transitionSprite` 淡入叠层；常态用呼吸 / 浮动 / 眨眼，不要整只硬切。
- 背景必须透明，不能带白底 / 地面阴影 / 桌沿残片（扒边除外）。
- `plblink_face` 在原图里是全透明图层，眨眼层现在是空操作；要做眨眼必须另找同一套的闭眼帧，不要自己画。
- 抚摸判定跟着姿势走：`SwaetPetting.HitHip / HitProud / HitCoy` 各一套坐标；侧边栏还要过 `SwaetHitMask`
  （透明的手肘内侧、两腿之间不能摸到空气）。改立绘后重新量 alpha 边界并同时改判定区。
- 改立绘后必须重新编译 DLL（资源嵌入）并在游戏里看一眼；不要只改 PNG 就算完成。

## 互动约束

- 不再有换装门槛 / 夜间换装 / `Ctrl+Shift+O`；`SwaetOutfits` 只保留原始装扮，`ResolveTexture` 现在委托给 `SwaetPoses`。
- 抚摸判定必须防误触：同一部位累计位移 + 至少 1 次反向 + 持续 380ms + 全局 3.5s / 同部位 7s 冷却；
  头部门槛 0.72 个立绘高度（好感不够时 ×1.35、多要求 1 次反向）。不要退回“鼠标划过就触发”。
- 自由立绘和侧边栏全身立绘共用同一套 `SwaetPetting.HitTest` 与状态机；侧边栏不能只做摸头。
- 被摸反应必须走 `SwaetBrain.Comment`（带当前话题 / 长期记忆 / 最近对话），按此刻的事现说；
  `SwaetPetting` 的台词池只做接口失败兜底，不要改回固定台词池。
- 所有真正说出口的台词都必须进 `SwaetMemory.Transcript`（`PetOverlay.Say` 统一记录）；
  侧边栏历史只认这份记录，不能只弹气泡不写内存。连续 3 秒内同内容台词自动去重。

## 代码约定

- C# / net10.0；注释用中文，写“为什么”而不是复述代码。
- 不新增外部依赖，除非确有必要并说明。
- 改 lazer 内部成员时优先用现有的反射辅助（`GameplayWatcher.ReadMember`），并加 try/catch。
- UI 线程 / 更新线程不要做网络请求；网络走后台，回更新线程再改 UI。
- 不要提交：`config.json`、`memory.json`、API Key、日志、`发布/`、`备份/`、`bin/`、`obj/`、
  测试截图 `测试/_v0*`、本机导出的 `她的提示词.md`。
- 不要为了让测试过而伪造数据；测试断言应指向真实行为或源码约束。

## 发布

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass -Force
.\打包发布.ps1
```

- `打包发布.ps1` 会编译 Release、抹掉 DLL 里的本机路径、做隐私自检，并填充 `发布/` 目录；**它不生成 zip**。
- `发布/` 被 gitignore，不提交；zip 另外打包，Release 上传 `SwaetPet-vX.Y.Z.zip`（内含 DLL + README）。
- 版本号只改两处：`SwaetPet.csproj` 和 `SwaetPanelFacts.Version`。
