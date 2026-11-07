# swaet 桌宠 · osu!lazer 插件

把桌宠 `swaet` 挂进 osu!lazer：打 mania 时她站在游戏画面上，实时看数据、说吐槽，也能聊天。
插件伪装成 ruleset 加载，实际是一个游戏内覆盖层（立绘 / 气泡 / 侧边栏 / 对话）。

当前版本：`0.5.19`。对应 osu!lazer `2026.916.0` / `net10.0`。

## 功能

- **侧边栏**：粉色玻璃主侧边栏，固定吸附屏幕左 / 右半屏；聊天、记录、设置都在这里。
- **两种形态互斥**：侧边栏打开时收起自由立绘 / 自由气泡；关闭后恢复表情、摸头、拖动。
- **表情同步**：自由立绘和侧边栏头像共用同一张脸；侧边栏展开时表情计时也照常推进。
- **设置侧边栏**：桌宠 / 对话 / 外观 / 声音 / 智能 / 角色 / 快捷键；顶部可按关键词搜索。
- **聊天与记忆**：短期原话、当前话题、长期记忆、滚动摘要、账号画像、上下文账本。
- **账号数据**：读本地 osu! 登录账号的 pp / 排名 / acc / 时长，问起直接答。
- **打图实时评论**：断连、miss、准度、段落密度、歌曲进度、日常话题；按场景挑角度，不是固定台词。
- **评论预算**：按谱面长度限制每局自动评论条数；结算评价必留。
- **本地谱面分析**：mania 键型 / 密度 / LN / 体力段 / rework 难度 / 分段。
- **分段问答**：问「第几段 / 这段什么配置 / 哪段最难」时，按段回答社区术语和段难度。
- **当前进度**：用本局 gameplay clock，不用游戏启动时间；当前段 / 前后半不会报错。
- **结算评价**：按成绩单评价 S / A / B…、FC、miss、连击。
- **主动搭话**：选歌界面评价当前图 / 排行榜；空闲时聊日常，可设间隔。
- **实时感官**：界面、音乐、判定音；需要时截一张游戏画面给她看（可选）。
- **联网搜索**：明确要求或外部事实时搜索；图内问题 / 纯应答 / 风格吐槽不走搜索。
- **后台省 token**：osu! 不在前台时暂停主动评论、读图、摘要和记忆压缩；主动聊天不受影响。
- **界面自愈**：哨兵检查卡住的请求、透明立绘、缺失难度、打图采样等状态。

## 项目结构

```text
SwaetPet/                 插件源码（C# / net10.0）
  Assets/                 立绘（编译时嵌入 DLL）
  SwaetPet.csproj
测试/                     自定义逻辑测试 / 模拟对话 / 提示词导出
  SwaetTest.csproj
  sunny_ref/              难度算法参考数据
docs/history/             历史记录（CHANGELOG / 旧任务 / 踩坑）
README.md                 本文件：现状
说明.md                   使用与设置说明
AGENTS.md                 给 coding agent 的仓库规则
构建并安装.bat            本机构建 + 替换 DLL
打包发布.ps1              生成发布包
```

## 构建

环境：Windows、.NET 10 SDK、能还原 `ppy.osu.Game`。

```powershell
dotnet build .\SwaetPet\SwaetPet.csproj -c Release
```

产物：

```text
SwaetPet\bin\Release\net10.0\osu.Game.Rulesets.SwaetPet.dll
```

`AssemblyName` 必须以 `osu.Game.Rulesets.` 开头，否则 lazer 不会加载。

## 运行测试

```powershell
dotnet build .\测试\SwaetTest.csproj -c Debug
.\测试\bin\Debug\net10.0\SwaetTest.exe
```

当前基线：**714 / 714**。

无参数跑完整逻辑测试；也支持 `prompt` / `sim` / `human` / `quality` / `chat` / `live` / `think` / `map` 等调试入口（见 `测试/TestMain.cs`）。

## 安装

1. **完全退出 osu!lazer**（DLL 被占用时无法替换）。
2. 把 `osu.Game.Rulesets.SwaetPet.dll` 放进 lazer 数据目录的 `rulesets\`：
   - 便携版 / 自定义安装：`<lazer 目录>\rulesets\`
   - 默认安装：`%LOCALAPPDATA%\osulazer\current\rulesets\`（以实际安装为准）
3. 启动游戏，按 `Ctrl+Shift+J`（或点右上角粉色标签 / 顶部爱心）打开侧边栏；
   点底栏「设置」，在「智能」里填入自己的 AI API Key。

配置由插件自动生成在 lazer 数据目录的 `swaet\config.json`，**不要提交到仓库**。
原生 osu! 设置里没有 swaet 功能页；`设置 → 按键设置 → swaet` 只保留「打开 / 收起 swaet 侧边栏」这一条。

## 文档

- [说明.md](说明.md)：安装、设置、排错。
- [AGENTS.md](AGENTS.md)：给 AI / 维护者的仓库规则、构建测试命令、硬约束。
- [docs/history/CHANGELOG.md](docs/history/CHANGELOG.md)：历史版本记录（按需查，默认不进上下文）。

## 注意

- 立绘、人格文本和提示词是这个项目的一部分；二次分发前请确认素材使用权。
- 插件只读取游戏公开状态和本机窗口信息；API Key 只保存在本机配置，不会写进仓库。
- 构建产物、发布包、测试运行目录、本地配置、日志、历史记录由 `.gitignore` / 文档分层隔开。
