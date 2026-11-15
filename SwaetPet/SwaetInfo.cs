using System;
using System.Collections.Generic;
using System.Text;

namespace SwaetPet
{
    /// <summary>
    /// 她主动查本地资料时用的「资料卡」。
    ///
    /// 2026-11-08 用户要求：账号、个人信息、好友、聊天、谱面列表都要能查到；
    /// 但全量塞进上下文会爆 token，所以这里**按查询词只取相关的那一块**：
    ///   [[info: 账号]] / [[info: 好友 名字]] / [[info: 聊天 名字]] / [[info: 谱面 6星 4K 叠]]
    ///
    /// 2026-11-14：加了 <c>includeHelp / includeSenses</c>。工具循环里只返回**真查到的数据**，
    /// 不返回"你可以查这些"的菜单，也不重复塞实时感官 —— 那些是提示词的事，不是结果。
    ///
    /// 资料本身不是台词，更不是模板；由模型按问题自己挑。
    /// 必须在**更新线程**调用（会读 lazer 的当前图、ChannelManager、BeatmapManager）；
    /// 聊天那边通过 <see cref="SwaetPlugin.Post"/> 切回来再取。
    /// </summary>
    internal static class SwaetInfo
    {
        public static string Build(SwaetMemory? memory, string? query = null,
                                   bool includeSenses = true, bool includeHelp = true)
        {
            string q = (query ?? "").Trim();

            bool recommended = q.Contains("推荐难度", StringComparison.Ordinal)
                               || q.Contains("recommended", StringComparison.OrdinalIgnoreCase);

            bool account = recommended
                           || hasAny(q, "账号", "账户", "个人信息", "个人资料", "我的信息", "我的资料",
                                     "主页", "pp", "排名", "段位", "等级", "时长", "入坑", "注册",
                                     "acc", "准确率", "统计", "粉丝", "4k", "7k");

            bool friends = !recommended
                           && (hasAny(q, "好友", "朋友", "关注列表", "互关", "玩家", "用户")
                               || SwaetOsuData.FindFriend(q) != null);

            bool chat = !recommended && hasAny(q, "聊天", "私聊", "频道", "消息", "记录", "说过", "对话");

            // 「这张图 / 现在这首」优先于「谱面列表检索」，否则会被当成找图。
            bool current = !recommended
                           && !friends
                           && !chat
                           && hasAny(q, "这张图", "这个图", "这张", "当前", "现在", "这首", "这首歌", "在放", "在打");

            bool beatmap = !recommended
                           && !friends
                           && !chat
                           && !current
                           && hasAny(q, "谱面", "谱库", "图库", "列表", "找一张", "找图", "星", "键", "bpm", "图",
                                     "多少张", "几张", "最近打", "没打过", "未玩", "最难", "最简单");

            bool music = hasAny(q, "曲库", "歌单", "收藏", "音乐", "播放器", "队列", "在放");

            var parts = new List<string>();

            // 任何查询都带一眼“此刻”，但很短；不把整段画面当答案。
            if (includeSenses)
            {
                string senses = SwaetSenses.Describe();

                if (senses.Length > 0)
                    parts.Add(senses);
            }

            if (account)
                Add(parts, SwaetOsuData.ProfileDossier());

            if (friends)
                Add(parts, SwaetOsuData.FriendsDossier(q));

            if (chat)
            {
                Add(parts, SwaetOsuData.ChatDossier(q));

                string memoryChat = SwaetOsuData.MemoryChatDossier(memory, q);

                if (memoryChat.Length > 0)
                    Add(parts, memoryChat);
            }

            if (beatmap)
                Add(parts, SwaetOsuData.BeatmapDossier(q));

            if (current)
            {
                string map = SwaetPlugin.Instance?.Idle?.DescribeSelectedMap() ?? "";

                if (map.Length > 0)
                    Add(parts, map);
            }

            if (music)
            {
                string player = SwaetPlugin.Instance?.Sidebar?.MusicPlayer?.DescribeForPrompt() ?? "";

                if (player.Length > 0)
                    Add(parts, player);
            }

            if (parts.Count == 0)
            {
                if (!includeHelp)
                    return "";

                var help = new StringBuilder();
                help.AppendLine("【本地 osu 资料可以查】");
                help.AppendLine("- [[info: 账号]]：账号 + 个人信息（pp / 排名 / 等级 / 时长 / 4K·7K / 注册时间 / 主页资料）");
                help.AppendLine("- [[info: 好友]] / [[info: 好友 名字]]：好友数量、在线、互关、按名字找");
                help.AppendLine("- [[info: 聊天]] / [[info: 聊天 名字]]：osu 频道 / 私聊 / 最近消息，以及你和主人的聊天记录");
                help.AppendLine("- [[info: 谱面]] / [[info: 谱面 6星 4K 叠]] / [[info: 谱面 最近]]：本地谱面列表统计与检索");

                return help.ToString().Trim();
            }

            var sb = new StringBuilder();
            sb.AppendLine("【你刚去本地查到的资料（不是记忆，也不是猜的；和旧话冲突时以这份为准）】");

            foreach (string part in parts)
                sb.AppendLine(part);

            sb.AppendLine("（上面只是资料，按他问的挑，别整段念；这里没有的，外面的事用 [[search]] 查，别编。）");

            return sb.ToString().Trim();
        }

        private static void Add(List<string> parts, string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
                parts.Add(text);
        }

        private static bool hasAny(string text, params string[] words)
        {
            foreach (string word in words)
            {
                if (text.Contains(word, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
