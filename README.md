# Swaet 桌宠

打图的时候太安静了，想有人坐在旁边一起看。

于是把桌宠 `swaet` 塞进了 osu!lazer：她会实时看你打图，根据谱面难度、当前准度、combo 这些数据说话，也能聊天。

![打图时](docs/screenshots/gameplay.png)

当前版本 `0.7.3`，只支持 **osu!lazer + mania**（Windows）。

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

## 她长什么样

![侧边栏](docs/screenshots/sidebar.png)

![选歌时](docs/screenshots/songselect.png)

三种站姿：

![三种站姿](docs/preview.png)

立绘是 AI 生成后再手工修的，参考的是我自己的头像「流汗黄豆」；不是画师原画。

## 说明

- API 按量计费，费用由 DeepSeek / 阿里云收取；不填 Key 她不会说话。
- 立绘边缘可能还有一点瑕疵，在意的话可以自己换图。
- 只支持 Windows。
- 目前没有闭眼帧，眨眼暂时不会真的闭眼。

## 这是什么（以及不是什么）

- **只读的桌面宠物覆盖层**：借 ruleset 的加载机制进游戏，只读取界面 / 成绩 / 谱面数据，用来显示立绘、气泡和聊天。
- **不是玩法 ruleset**：不新增模式，不改判定、输入、成绩、谱面下载，也不提供任何对局优势；不上传成绩、不改 PP。
- **只用官方 osu!lazer**：不会要求你换非官方构建来绕过限制。
- 如果官方以后收紧 ruleset 加载，它可能失效；失效就等更新，不绕过。

## 反馈 / 更新

- 遇到 bug 或有想法：开一个 [Issue](https://github.com/Power-linkawa/SwaetPet/issues)。
- 更新看 [Releases](https://github.com/Power-linkawa/SwaetPet/releases)。
- 维护随缘：Issue 会看，但不保证回复时间；急的话可以自己改（代码是 MIT）。

## 开发

构建、测试和目录结构见 [AGENTS.md](AGENTS.md)；用户手册和每个设置项见 [说明.md](说明.md)。

## 隐私 / 素材

- 隐私说明见 [PRIVACY.md](PRIVACY.md)：API Key 只存本地，没有遥测。
- 用到的开源项目和参考见 [CREDITS.md](CREDITS.md)。

## License

- 代码：[MIT](LICENSE)
- 立绘 / 角色形象不在 MIT 范围内，转载或商用请先问作者。
