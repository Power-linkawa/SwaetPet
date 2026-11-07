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

- 无参数跑完整逻辑测试；当前基线 **714 / 714**。
- 也支持 `prompt` / `sim` / `human` / `quality` / `chat` / `live` / `think` / `map` 等调试入口（见 `测试/TestMain.cs`）。
- 改行为/预算/提示词时，必须补或改对应 `Check(...)`，并跑完整测试。
- 不要把它改成 xUnit；现有测试台和输出格式是本仓库的约定。

## 目录

```text
SwaetPet/                 插件源码
  测试/                   自定义测试台
  Assets/                 立绘（嵌入 DLL）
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
- 问难度/分段/键型时，数据必须来自 `MapDifficulty` / `ChartSegments` / `GameplayWatcher`，不许模型自己编。
- 账号 pp/排名只来自本地登录账号的 `PlayerProfile`；不许说“只看得到屏幕/摸不着账号”。
- 打图进度用 `GameplayClockContainer.CurrentTime`，**不要用 `player.Time`**（那是进程时间）。
- 自动评论有每局预算；结算是例外，必须保留。
- 聊天按信息量分配 `max_tokens`；数据/账号问题保留 500，不要一刀切。
- 记忆分层：`History` 是最近原话；更早靠当前话题、重要旧话、长期记忆、滚动摘要、上下文账本。不要让“省 token”误删这些层。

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

## 当前重点

- 保持人设：嘴硬、害羞、吃醋、会顶嘴；出口闸门只清“屏幕/面板/数据”类舞台说明，不要洗掉情绪动作。
- 保持数据准确：账号、打图计时、分段、难度、评论预算。
- 省 token 但不牺牲功能：优先砍自动请求、历史冗余、重复 system；不要砍账号/谱面/长期记忆。
