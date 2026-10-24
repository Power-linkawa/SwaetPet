# swaet 桌宠 · osu!lazer 插件

把桌面版桌宠「swaet」做成 osu!lazer 插件：打 mania 时她站在游戏画面上，实时看着你打图、说吐槽，也能跟她聊天。插件伪装成规则集加载，实际是一个挂在游戏里的立绘 / 气泡 / 对话层。

> 代码和提示词仍在快速迭代，具体版本变化见 [CHANGELOG.md](CHANGELOG.md)。

## 功能

- **打图实时评论**：断连、miss、准度、段落密度、歌曲进度、日常话题；不是固定台词，按场景挑角度。
- **结算评价**：结算界面按成绩单评价，支持 S / A / B…、FC、miss、连击。
- **聊天与记忆**：短期对话、长期记忆、滚动摘要、账号画像；支持多轮上下文和指代。
- **情绪 / 表情**：按玩家说的话和强度产生持续情绪，影响表情权重；立绘有 10 张表情。
- **主动搭话**：选歌界面评价当前图 / 排行榜，空闲时聊日常；可设置间隔。
- **后台省 token**：osu! 不在前台时暂停主动评论、读图、摘要和记忆压缩；主人主动聊天不受影响。
- **界面自愈**：哨兵检查卡住的请求、透明立绘、缺失难度、打图采样等状态。
- **本地难度分析**：mania 键型 / 密度 / LN / 体力段等（不依赖外部服务）。

## 项目结构

```
SwaetPet/                插件源码（C# / net10.0）
  Assets/                10 张 2048x2048 立绘（编译时嵌入 DLL）
  SwaetPet.csproj
测试/                    逻辑测试 / 模拟对话 / 提示词导出
  SwaetTest.csproj
  sunny_ref/             难度算法参考数据
CHANGELOG.md             版本记录
说明.md                  安装与设置说明（较长，含截图外的细节）
构建并安装.bat           本机构建 + 替换 DLL
打包发布.ps1             生成发布包
```

## 构建

环境：

- Windows
- .NET 10 SDK
- 能还原 `ppy.osu.Game`（项目引用 `2026.916.0`）

```powershell
dotnet build .\SwaetPet\SwaetPet.csproj -c Release
```

产物：

```
SwaetPet\bin\Release\net10.0\osu.Game.Rulesets.SwaetPet.dll
```

`AssemblyName` 必须以 `osu.Game.Rulesets.` 开头，否则 lazer 不会加载。

## 安装

1. **完全退出 osu!lazer**（DLL 被占用时无法替换）。
2. 把 `osu.Game.Rulesets.SwaetPet.dll` 放进 lazer 数据目录的 `rulesets\`：
   - 便携版 / 自定义安装：`<lazer 目录>\rulesets\`
   - 默认安装：`%LOCALAPPDATA%\osulazer\current\rulesets\`（以实际安装为准）
3. 启动游戏，打开 `设置 → 游戏 → ♡ swaet 桌宠`，填入自己的 AI API Key。

配置由插件自动生成在 lazer 数据目录的 `swaet\config.json`，**不要提交到仓库**。

## 运行测试

```powershell
dotnet build .\测试\SwaetTest.csproj -c Release
.\测试\bin\Release\net10.0\SwaetTest.exe
```

无参数跑完整逻辑测试；也支持 `sim` / `prompt` / `quality` / `chat` / `live` / `think` / `map` 等调试模式（见 `测试/TestMain.cs`）。

## 说明

- 立绘、人格文本和提示词是这个项目的一部分；如果你二次分发，请先确认素材使用权。
- 插件只读取游戏公开状态和本机窗口信息；API Key 只保存在本机配置里，不会写进仓库。
- 需要排除的文件（构建产物、发布包、测试运行目录、本地配置、日志）见 `.gitignore`。
