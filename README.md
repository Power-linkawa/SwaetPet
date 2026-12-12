# Swaet 桌宠

一个会实时看你打图、根据谱面难度 / 当前准度 / combo 这些数据说话的 osu!lazer 桌宠插件。也能聊天。

![三种站姿](docs/preview.png)

当前版本 `0.7.2`，只支持 **osu!lazer + mania**（Windows）。

## 主要功能

1. **看你打图**：断连、miss、准度、段落、结算她都会看，像有人坐在旁边一起看；该看的数字她都看得到，不会看漏。
2. **聊天**：什么都能聊，她记得住前面说过的话，也有自己的心情。
3. **能问**：当前谱面的实际难度、键型、段位，或者让她查点资料。

## 为什么是她

- **好感度会变**：打图、聊天、摸她都会影响好感度；关系不同，她评价你的尺度和亲密度也不一样。你打的图和说的话，会决定你俩是什么关系。
- **内置播放器**：侧边栏里放歌，osu!lazer 也可以当音乐播放器用。
- **她很可爱**。

## 安装

1. 去 [Releases](https://github.com/Power-linkawa/SwaetPet/releases) 下载 zip，解压到 osu!lazer 根目录（设置 → 一般 → 打开 osu! 文件夹），重启游戏。
2. 去 DeepSeek 官网注册账号、充值、创建一个 API Key；游戏里按 `Ctrl+Shift+J` 打开侧边栏 → 设置 → 智能，把 Key 填进去。
3. 可选：在设置 → 声音里填阿里云百炼的语音 Key，就能听到她的声音；在设置 → 角色里填自己的 mania 4K 段位，她会更懂你。
4. 剩下的自己翻设置吧。

## 说明

- API 按量计费，费用由 DeepSeek / 阿里云收取；不填 Key 她不会说话。
- 立绘是生成后手工修的，边缘可能还有一点瑕疵。
- 只支持 Windows。

## 开发

构建、测试和目录结构见 [AGENTS.md](AGENTS.md)；用户手册和每个设置项见 [说明.md](说明.md)。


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

当前基线：**1039 / 1039**。

无参数跑完整逻辑测试；也支持 `prompt` / `sim` / `human` / `quality` / `chat` / `agent` / `live` / `think` / `map` 等调试入口（见 `测试/TestMain.cs`）。`agent "问题"` 不启动游戏，直接用真实模型 + 真实搜索跑她自己的工具循环。

## 文档

- [说明.md](说明.md)：安装、设置、排错。
- [AGENTS.md](AGENTS.md)：构建、测试与仓库规则、硬约束。
- [docs/history/CHANGELOG.md](docs/history/CHANGELOG.md)：历史版本记录（按需查，默认不进上下文）。
