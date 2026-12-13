using System;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// 【你的面板】—— 她自己那块侧边栏长什么样、每一处是什么、现在显示什么。
    ///
    /// 用户 2026-12-12 第 3 条：「她需要知道面板的所有信息，以免在问到时说不知道」。
    /// 以前她手上只有好感度 / 心情 / 当前歌，别的（版本、在线胶囊、记录 / 设置按钮、
    /// 播放器、面板分区）一个字都没进提示词 —— 他问「面板上这个是干嘛的」只能含糊或编。
    ///
    /// ⚠️ 两条硬约束：
    ///   ① 不许写好感度数字（Persona 一直禁止她报好感度，问了就让他自己看）；
    ///   ② 不写权重 / 阈值 / 门槛 / 记忆块这类机制词（SwaetMetaGate 会判她说漏机制）。
    /// </summary>
    public static class SwaetPanelFacts
    {
        private static bool loggedOnce;

        /// <summary>面板版本（和 SwaetPet.csproj 的 &lt;Version&gt; 同步，见 AGENTS.md）。</summary>
        public const string Version = "0.7.4";

        private static readonly string[] Keywords =
        {
            "面板", "侧边栏", "侧栏", "界面", "版本", "在线", "online", "offline", "好感", "心情",
            "记录", "设置", "按钮", "图标", "播放器", "cd", "收起", "贴边", "胶囊", "立绘", "连接",
        };

        /// <summary>拼进 system 的整块；面板还没挂上时返回空串（不让她编）。</summary>
        public static string BuildPromptBlock(string? userText = null)
        {
            var plugin = SwaetPlugin.Instance;
            var cfg = plugin?.Config;
            var side = plugin?.Sidebar;

            if (cfg == null || side == null)
                return "";

            var player = side.MusicPlayer;

            string block = BuildPromptBlock(userText, cfg, side.IsOpen, side.SettingsOpen,
                                            player?.CurrentTitle, player?.IsPlaying == true);

            // 真机排查用：第一次接上打一行，确认她真的拿到了面板（不刷屏）。
            if (!loggedOnce && block.Length > 0)
            {
                loggedOnce = true;
                SwaetLog.Log($"[面板] 面板块已接入（{block.Length} 字，版本 {Version}）");
            }

            return block;
        }

        /// <summary>纯函数版：测试用，也方便以后别处复用。</summary>
        public static string BuildPromptBlock(string? userText, SwaetConfig cfg, bool isOpen, bool settingsOpen,
                                              string? musicTitle, bool playing)
        {
            var sb = new StringBuilder();
            sb.AppendLine("【你的面板】那是你自己的侧边栏（贴在他屏幕左缘或右缘、半屏宽），不是 osu 的界面，也不是谱面的难度卡片。");
            sb.AppendLine("- 顶栏：你的名字、版本胶囊、转盘 CD（点开本地曲库）、迷你播放条（歌名 / 歌手 / 进度 / 上一首·播放·下一首·模式）、全屏聊天、收起。");
            sb.AppendLine("- 立绘区：你本人的全身像（鼠标在上面蹭 = 摸头）、按钟点变的问候、状态行、在线胶囊、心情胶囊、好感度条。");
            sb.AppendLine("- 主体：你俩的聊天记录；底栏钟表 = 记录、键盘 = 快捷键、齿轮 = 二级设置；气泡右键 = 撤回并回退 / 引用这条。");

            if (LooksLikePanelQuestion(userText))
            {
                sb.AppendLine("- 设置分七类：桌宠（总开关 / 立绘常驻 / 只在 mania / 打图隐身 / 吸附哪边 / 大小 / 透明度 / 翻转 / 说话立绘 / 重置位置）、");
                sb.AppendLine("  对话（记忆轮数 / 成长 / 评价与吐槽开关 / 冷却 / 感知 / 读图）、外观（气泡开关 / 跟随 / 宽度 / 字号 / 透明度 / 打字机）、");
                sb.AppendLine("  声音（语音开关 / Key / 音色 / 音量 / 语速 / 音高 / 气声 / 语气 / 分段 / 打图念 / 聊天念）、");
                sb.AppendLine("  智能（Key / 接口 / 模型 / 思考强度 / 温度 / 长度 / 联网 / 搜索）、角色（额外人设 / 他自己的段位 / 好感倍率 / 直播弹幕）、");
                sb.AppendLine("  快捷键（当前绑定，去 osu 的按键设置里改）。他问到哪一项，就照这个说它是干嘛的。");
            }

            sb.Append("- 现在：面板").Append(isOpen ? "展开着" : "收着");

            if (settingsOpen)
                sb.Append("（正停在设置页）");

            sb.Append("，吸附在").Append(cfg.SidebarDockedRight ? "右侧" : "左侧");
            sb.Append("；版本 v").Append(Version);
            sb.Append("；在线状态 ").Append(OnlineText(cfg));
            sb.Append("；心情「").Append(SwaetMood.Label()).Append("」");

            if (string.IsNullOrWhiteSpace(musicTitle) || musicTitle == "还没有播放")
            {
                sb.Append("；播放器没在放");
            }
            else
            {
                sb.Append("；播放器里放着《").Append(musicTitle).Append("》");
                sb.Append(playing ? "（正在放）" : "（暂停着）");
            }

            sb.AppendLine("。");
            sb.Append("⚠️ 这是给你自己对照的说明，不是台词：他问哪一处就用你自己的话答，别整段念。");
            sb.Append("⚠️ 不许报好感度数字（这条一直有效），他问就让他自己看面板。");
            sb.Append("面板上没有余额、等级、战绩统计这些东西，他问就说没有，别编。");
            return sb.ToString();
        }

        /// <summary>面板胶囊的三种状态，和 SwaetSidebar 的画法保持一致。</summary>
        public static string OnlineText(SwaetConfig cfg)
            => !cfg.Enabled ? "OFFLINE" : string.IsNullOrWhiteSpace(cfg.ApiKey) ? "未连接" : "ONLINE";

        /// <summary>他这句话是不是在问面板本身（决定要不要带「设置七类」的详细说明）。</summary>
        public static bool LooksLikePanelQuestion(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string lower = text.ToLowerInvariant();

            foreach (string k in Keywords)
            {
                if (lower.Contains(k, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
