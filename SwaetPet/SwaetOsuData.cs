using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using osu.Game.Beatmaps;
using osu.Game.Online.API;
using osu.Game.Online.API.Requests;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Online.Chat;
using osu.Game.Users;

namespace SwaetPet
{
    /// <summary>
    /// 本地 osu! 资料的**检索器**。
    ///
    /// 2026-11-08 用户要求：账号、个人信息、好友、聊天、谱面列表都要能查到，
    /// 但全量塞进上下文会爆 token，所以这里不整库倾倒，而是按 `[[info: ...]]`
    /// 的查询词只取相关的那一块：
    ///   • 账号 / 个人信息（pp、排名、准确率、时长、等级、4K/7K、注册时间、主页资料）；
    ///   • 好友（数量、在线、互关、名字搜索）；
    ///   • osu 聊天频道 / 私聊 / 最近消息（名字或内容搜索）；
    ///   • 本地谱面列表（数量、星数范围、最近、未玩、键数、BPM、标签搜索）。
    ///
    /// ⚠️ 必须在**更新线程**调用（会碰 API bindable / ChannelManager / BeatmapManager）。
    /// </summary>
    internal static class SwaetOsuData
    {
        private static readonly Regex key_re = new(@"([4-9])\s*[kK]", RegexOptions.Compiled);
        private static readonly Regex star_range_re = new(@"(\d+(?:\.\d+)?)\s*(?:-|~|到|至)\s*(\d+(?:\.\d+)?)", RegexOptions.Compiled);
        private static readonly Regex star_single_re = new(@"(\d+(?:\.\d+)?)\s*(?:星|★)", RegexOptions.Compiled);

        // ==================== 账号 / 个人信息 ====================

        public static string ProfileDossier()
        {
            try
            {
                var plugin = SwaetPlugin.Instance;
                var api = plugin.Api;
                var user = api?.LocalUser.Value;

                if (user == null)
                    return "【账号】读不到当前登录账号（可能还没登录）。";

                var sb = new StringBuilder();
                sb.AppendLine("【账号 / 个人信息（本地登录账号，不是截图）】");

                string core = PlayerProfile.Describe(plugin.CurrentRuleset, plugin.Statistics, api,
                                                     plugin.RulesetStore, allowFetch: false);

                if (core.Length == 0)
                    core = user.Username;

                sb.AppendLine(core);

                var bits = new List<string>();

                if (user.CountryCode != CountryCode.Unknown)
                    bits.Add($"国家/地区 {user.CountryCode}");

                if (user.JoinDate != default)
                {
                    int days = Math.Max(0, (DateTimeOffset.Now - user.JoinDate).Days);
                    bits.Add($"注册 {user.JoinDate:yyyy-MM-dd}（{days} 天）");
                }

                if (user.LastVisit is { } last)
                    bits.Add($"上次在线 {last.LocalDateTime:yyyy-MM-dd HH:mm}");

                if (user.IsSupporter)
                    bits.Add($"支持者 Lv{user.SupportLevel}");

                if (user.FollowerCount > 0)
                    bits.Add($"粉丝 {user.FollowerCount}");

                if (user.MappingFollowerCount > 0)
                    bits.Add($"谱面关注 {user.MappingFollowerCount}");

                if (user.RankedBeatmapsetCount > 0)
                    bits.Add($"Ranked 谱面 {user.RankedBeatmapsetCount}");

                if (user.LovedBeatmapsetCount > 0)
                    bits.Add($"Loved 谱面 {user.LovedBeatmapsetCount}");

                if (user.PendingBeatmapsetCount > 0)
                    bits.Add($"Pending 谱面 {user.PendingBeatmapsetCount}");

                if (user.GraveyardBeatmapsetCount > 0)
                    bits.Add($"Graveyard 谱面 {user.GraveyardBeatmapsetCount}");

                if (user.FavouriteBeatmapsetCount > 0)
                    bits.Add($"收藏谱面集 {user.FavouriteBeatmapsetCount}");

                if (user.ScoresBestCount > 0)
                    bits.Add($"最佳成绩 {user.ScoresBestCount}");

                if (user.ScoresFirstCount > 0)
                    bits.Add($"#1 成绩 {user.ScoresFirstCount}");

                if (user.ScoresRecentCount > 0)
                    bits.Add($"近期成绩 {user.ScoresRecentCount}");

                if (user.BeatmapPlayCountsCount > 0)
                    bits.Add($"玩过的图 {user.BeatmapPlayCountsCount}");

                if (user.Kudosu?.Total > 0)
                    bits.Add($"kudosu {user.Kudosu.Total}");

                if (user.PostCount > 0)
                    bits.Add($"论坛帖 {user.PostCount}");

                if (user.CommentsCount > 0)
                    bits.Add($"评论 {user.CommentsCount}");

                if (!string.IsNullOrWhiteSpace(user.Title))
                    bits.Add($"头衔「{user.Title}」");

                if (!string.IsNullOrWhiteSpace(user.Location))
                    bits.Add($"所在地「{user.Location}」");

                if (!string.IsNullOrWhiteSpace(user.Occupation))
                    bits.Add($"职业「{user.Occupation}」");

                if (!string.IsNullOrWhiteSpace(user.Interests))
                    bits.Add($"兴趣「{Clip(user.Interests, 60)}」");

                if (!string.IsNullOrWhiteSpace(user.Website))
                    bits.Add($"网站 {Clip(user.Website, 60)}");

                if (!string.IsNullOrWhiteSpace(user.Twitter))
                    bits.Add($"Twitter {user.Twitter}");

                if (!string.IsNullOrWhiteSpace(user.Discord))
                    bits.Add($"Discord {user.Discord}");

                if (user.Badges is { Length: > 0 })
                    bits.Add($"徽章 {user.Badges.Length} 枚");

                if (bits.Count > 0)
                    sb.AppendLine(string.Join("，", bits));

                // 如果 API 的 /me 带了各模式统计，把没有在 core 里出现过的模式补上。
                if (user.RulesetsStatistics is { Count: > 0 })
                {
                    foreach (var pair in user.RulesetsStatistics)
                    {
                        if (pair.Value == null)
                            continue;

                        string line = ShortStats(pair.Key, pair.Value);

                        if (line.Length > 0)
                            sb.AppendLine(line);
                    }
                }

                return sb.ToString().TrimEnd();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[资料] 读账号 / 个人信息失败");
                return "【账号】读账号资料时出错了，只能拿到一部分。";
            }
        }

        private static string ShortStats(string mode, UserStatistics s)
        {
            var bits = new List<string>();

            if (s.PP is > 0)
                bits.Add($"pp {s.PP.Value:N0}");

            if (s.GlobalRank is > 0)
                bits.Add($"全球 #{s.GlobalRank.Value:N0}");

            if (s.CountryRank is > 0)
                bits.Add($"国内 #{s.CountryRank.Value:N0}");

            if (s.Accuracy > 0)
            {
                double acc = s.Accuracy <= 1 ? s.Accuracy * 100 : s.Accuracy;
                bits.Add($"acc {acc:F2}%");
            }

            if (s.PlayCount > 0)
                bits.Add($"游玩 {s.PlayCount:N0} 次");

            if (s.PlayTime is > 0)
                bits.Add($"时长 {s.PlayTime.Value / 3600.0:F1} 小时");

            if (s.Level.Current > 0)
                bits.Add($"等级 {s.Level.Current}");

            if (s.MaxCombo > 0)
                bits.Add($"最高连 {s.MaxCombo:N0}");

            if (s.TotalScore > 0)
                bits.Add($"总分 {s.TotalScore:N0}");

            if (s.RankedScore > 0)
                bits.Add($"ranked 分 {s.RankedScore:N0}");

            if (s.TotalHits > 0)
                bits.Add($"总判定 {s.TotalHits:N0}");

            if (s.GradesCount.SSPlus is > 0)
                bits.Add($"SS+ {s.GradesCount.SSPlus}");

            if (s.GradesCount.SS > 0)
                bits.Add($"SS {s.GradesCount.SS}");

            if (s.GradesCount.SPlus is > 0)
                bits.Add($"S+ {s.GradesCount.SPlus}");

            if (s.GradesCount.S > 0)
                bits.Add($"S {s.GradesCount.S}");

            if (s.GradesCount.A > 0)
                bits.Add($"A {s.GradesCount.A}");

            if (s.ReplaysWatched > 0)
                bits.Add($"看回放 {s.ReplaysWatched:N0}");

            if (s.Variants != null)
            {
                foreach (var v in s.Variants)
                {
                    string label = v.VariantType switch
                    {
                        UserStatistics.RulesetVariant.FourKey => "4K",
                        UserStatistics.RulesetVariant.SevenKey => "7K",
                        _ => v.Mode,
                    };

                    var vb = new List<string>();

                    if (v.PP > 0)
                        vb.Add($"pp {v.PP:N0}");

                    if (v.GlobalRank is > 0)
                        vb.Add($"全球 #{v.GlobalRank:N0}");

                    if (v.CountryRank is > 0)
                        vb.Add($"国内 #{v.CountryRank:N0}");

                    if (vb.Count > 0)
                        bits.Add($"{label} " + string.Join(" / ", vb));
                }
            }

            return bits.Count == 0 ? "" : $"【{mode}】" + string.Join("，", bits);
        }

        // ==================== 好友 ====================

        public static string FriendsDossier(string query)
        {
            try
            {
                var api = SwaetPlugin.Instance.Api;

                if (api?.LocalUserState?.Friends == null)
                    return "【好友】读不到好友列表（可能还没登录 / 还没拉回来）。";

                var friends = api.LocalUserState.Friends
                                 .Select(r => r.TargetUser)
                                 .Where(u => u != null)
                                 .Select(u => u!)
                                 .ToList();

                if (friends.Count == 0)
                    return "【好友】本地好友列表是空的（也可能是还没加载完）。";

                int online = friends.Count(u => u.WasRecentlyOnline);
                int mutual = api.LocalUserState.Friends.Count(r => r.Mutual);

                // 他可能说「chocomint 的玩家数据」——先认完整好友名；没有才退回关键词过滤。
                string? named = friends
                    .Where(u => !string.IsNullOrWhiteSpace(u.Username)
                                && query != null
                                && query.Contains(u.Username, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(u => u.Username.Length)
                    .Select(u => u.Username)
                    .FirstOrDefault();

                string filter = named
                                ?? CleanQuery(query, "好友", "朋友", "都有谁", "有谁", "列表", "几个", "多少",
                                              "我的", "玩家", "资料", "数据", "信息", "一下", "看看");

                var matched = filter.Length == 0
                    ? friends
                    : friends.Where(u => u.Username.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                         || u.Id.ToString() == filter).ToList();

                var sb = new StringBuilder();
                sb.AppendLine($"【好友】共 {friends.Count} 个，最近在线 {online} 个，互关 {mutual} 个。");

                if (filter.Length > 0 && matched.Count == 0)
                {
                    sb.AppendLine($"没找到名字里带「{filter}」的好友；现有好友：{string.Join("、", friends.Take(30).Select(u => u.Username))}"
                                  + (friends.Count > 30 ? $" 等 {friends.Count} 人" : ""));
                    return sb.ToString().TrimEnd();
                }

                var ordered = matched
                    .OrderByDescending(u => u.WasRecentlyOnline)
                    .ThenBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                    .Take(40)
                    .ToList();

                foreach (var u in ordered)
                {
                    string state = u.WasRecentlyOnline ? "最近在线" : "离线";
                    string mutualText = api.LocalUserState.Friends
                        .FirstOrDefault(r => r.TargetUser?.Id == u.Id)?.Mutual == true ? "，互关" : "";
                    string country = u.CountryCode.ToString();

                    sb.AppendLine($"- {u.Username}（id {u.Id}，{state}{mutualText}"
                                  + (string.IsNullOrWhiteSpace(country) ? "" : $"，{country}")
                                  + "）");
                }

                if (matched.Count > ordered.Count)
                    sb.AppendLine($"（只列前 {ordered.Count} 个；找具体的人可以说「好友 名字」。）");

                return sb.ToString().TrimEnd();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[资料] 读好友列表失败");
                return "【好友】读好友列表时出错了。";
            }
        }

        /// <summary>
        /// 好友的完整资料（pp / 排名 / 地图数等）。好友列表本身只带基础字段，
        /// 所以这里按需向 osu! API 拉一次 `GetUserRequest`；拉不到就退回本地基础资料。
        /// 只在他这句话里点到某个好友名字时才触发，不会对每个好友都联网。
        /// </summary>
        public static async Task<string> FriendProfileAsync((APIUser User, bool Mutual)? match, CancellationToken token,
                                                             string label = "好友资料")
        {
            if (match == null)
                return "";

            var (local, mutual) = match.Value;

            SwaetLog.Log($"[好友] 他在问 {local.Username}，拉一次各模式主页资料…");

            var (personal, byMode) = await fetchStatsAsync(local.Username, token).ConfigureAwait(false);
            APIUser full = personal ?? local;

            SwaetLog.Log($"[好友] {full.Username}：拉到 {byMode.Count} 个模式"
                         + $"（{string.Join(" / ", byMode.Keys)}）");

            var sb = new StringBuilder();
            sb.AppendLine($"【{label}：{full.Username}】");

            var bits = new List<string>();

            if (full.Id > 0)
                bits.Add($"id {full.Id}");

            if (full.CountryCode != CountryCode.Unknown)
                bits.Add($"国家/地区 {full.CountryCode}");

            bits.Add(full.WasRecentlyOnline ? "最近在线" : "离线");

            if (mutual)
                bits.Add("互关");

            if (full.IsSupporter)
                bits.Add($"支持者 Lv{full.SupportLevel}");

            if (full.FollowerCount > 0)
                bits.Add($"粉丝 {full.FollowerCount}");

            if (full.MappingFollowerCount > 0)
                bits.Add($"谱面关注 {full.MappingFollowerCount}");

            if (full.RankedBeatmapsetCount > 0)
                bits.Add($"Ranked 谱面 {full.RankedBeatmapsetCount}");

            if (full.LovedBeatmapsetCount > 0)
                bits.Add($"Loved 谱面 {full.LovedBeatmapsetCount}");

            if (full.JoinDate != default)
                bits.Add($"注册 {full.JoinDate:yyyy-MM-dd}");

            if (full.LastVisit is { } visit)
                bits.Add($"上次在线 {visit.LocalDateTime:yyyy-MM-dd HH:mm}");

            if (bits.Count > 0)
                sb.AppendLine(string.Join("，", bits));

            bool hasStats = false;

            foreach (var pair in byMode)
            {
                string line = ShortStats(pair.Key, pair.Value);

                if (line.Length > 0)
                {
                    sb.AppendLine(line);
                    hasStats = true;
                }
            }

            if (!hasStats)
            {
                // 退回到本地缓存 / 单模式 statistics（有些响应只有 `statistics`）。
                var single = full.Statistics;

                if (single != null
                    && (single.PP is > 0 || single.GlobalRank is > 0 || single.PlayCount > 0 || single.Accuracy > 0))
                {
                    string line = ShortStats("osu", single);

                    if (line.Length > 0)
                    {
                        sb.AppendLine(line);
                        hasStats = true;
                    }
                }
            }

            if (!hasStats && full.Rank is { Rank: > 0 } rank)
            {
                sb.AppendLine($"全球排名 #{rank.Rank:N0}" + (string.IsNullOrWhiteSpace(full.PlayMode) ? "" : $"（{full.PlayMode}）"));
                hasStats = true;
            }

            if (!hasStats)
                sb.AppendLine("（好友列表里只有基础资料；他的 pp / 排名这次没从 API 拉回来。）");

            return sb.ToString().TrimEnd();
        }

        /// <summary>在更新线程调用：他这句话里有没有点到某个好友的名字。</summary>
        public static (APIUser User, bool Mutual)? FindFriend(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return null;

            var state = SwaetPlugin.Instance.Api?.LocalUserState;

            if (state?.Friends == null)
                return null;

            string text = query!;
            APIUser? best = null;
            bool bestMutual = false;
            int bestLength = 0;

            foreach (var relation in state.Friends)
            {
                var user = relation.TargetUser;

                if (user == null || string.IsNullOrWhiteSpace(user.Username))
                    continue;

                if (!text.Contains(user.Username, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (user.Username.Length > bestLength)
                {
                    best = user;
                    bestMutual = relation.Mutual;
                    bestLength = user.Username.Length;
                }
            }

            return best == null ? null : (best, bestMutual);
        }

        /// <summary>
        /// 从「帮我看看 Moriko_ 的玩家数据」里抠出玩家名；只认后面跟着
        /// 资料 / 数据 / 主页 / 账号 / 玩家 的英文名，避免把普通聊天当成查人。
        /// </summary>
        public static string? ExtractPlayerName(string? query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return null;

            string text = query!;

            var m = Regex.Match(text,
                @"(?:看看|查一下|查查|搜一下|查|了解)\s*([A-Za-z0-9_\-\[\]]{2,32})\s*(?:的|玩家|资料|数据|主页|账号|是谁)",
                RegexOptions.IgnoreCase);

            if (!m.Success)
            {
                m = Regex.Match(text,
                    @"^\s*([A-Za-z0-9_\-\[\]]{2,32})\s*(?:的)?(?:玩家|资料|数据|主页|账号|是谁)",
                    RegexOptions.IgnoreCase);
            }

            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        /// <summary>非好友的玩家：按名字拉各模式主页，格式和好友资料一致。</summary>
        public static async Task<string> PlayerProfileAsync(string username, CancellationToken token)
        {
            var seed = new APIUser { Username = username };
            return await FriendProfileAsync((seed, false), token, "玩家资料").ConfigureAwait(false);
        }

        private static async Task<(APIUser? Personal, Dictionary<string, UserStatistics> Stats)> fetchStatsAsync(
            string username, CancellationToken token)
        {
            var stats = new Dictionary<string, UserStatistics>(StringComparer.OrdinalIgnoreCase);
            APIUser? personal = null;

            // chocomint 这类标准玩家 mania 是 0 pp；只拉 mania 会误报「没数据」。
            // 四个模式都拉一次，能拿到哪个算哪个。
            foreach (string mode in new[] { "osu", "mania", "taiko", "fruits" })
            {
                var user = await fetchUserAsync(username, mode, token).ConfigureAwait(false);

                if (user == null)
                    continue;

                personal ??= user;

                var s = user.Statistics;

                if (s != null
                    && (s.PP is > 0 || s.GlobalRank is > 0 || s.PlayCount > 0 || s.Accuracy > 0))
                    stats[mode] = s;
            }

            return (personal, stats);
        }

        private static async Task<APIUser?> fetchUserAsync(string username, string mode, CancellationToken token)
        {
            var api = SwaetPlugin.Instance.Api;

            if (api == null || !api.IsLoggedIn)
                return null;

            var tcs = new TaskCompletionSource<APIUser?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var ruleset = SwaetPlugin.Instance.RulesetStore?.GetRuleset(mode)
                          ?? SwaetPlugin.Instance.CurrentRuleset;

            var request = new GetUserRequest(username, ruleset);

            SwaetLog.Log($"[好友] GetUserRequest {mode}：ruleset={ruleset?.ShortName ?? "null"}");

            request.Success += user =>
            {
                SwaetLog.Log($"[好友] GetUserRequest 成功：{user?.Username}，pp={user?.Statistics?.PP}");
                tcs.TrySetResult(user);
            };

            request.Failure += e =>
            {
                SwaetLog.Warn($"[好友] GetUserRequest 失败：{e?.Message}");
                tcs.TrySetResult(null);
            };

            var queued = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                SwaetPlugin.Instance.Post(() =>
                {
                    try
                    {
                        api.Queue(request);
                        queued.TrySetResult(true);
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[资料] 拉好友资料请求失败");
                        queued.TrySetResult(false);
                    }
                });
            }
            catch
            {
                return null;
            }

            var queueDone = await Task.WhenAny(queued.Task, Task.Delay(1500, token)).ConfigureAwait(false);

            if (queueDone != queued.Task)
                return null;

            var done = await Task.WhenAny(tcs.Task, Task.Delay(4000, token)).ConfigureAwait(false);

            if (done != tcs.Task)
            {
                SwaetLog.Warn($"[资料] 拉好友「{username}」资料超时");
                return null;
            }

            return await tcs.Task.ConfigureAwait(false);
        }

        // ==================== osu 聊天 ====================

        public static string ChatDossier(string query)
        {
            try
            {
                var manager = GameplayWatcher.ReadMember(SwaetPlugin.Instance.Game, "channelManager") as ChannelManager;

                if (manager == null)
                    return "【osu 聊天】读不到聊天频道（插件拿不到 ChannelManager）。";

                var channels = manager.JoinedChannels.ToList();

                if (channels.Count == 0)
                    return "【osu 聊天】现在没有加入任何聊天频道（公开频道 / 私聊都算）。";

                string filter = CleanQuery(query, "聊天", "私聊", "频道", "消息", "最近", "记录",
                                           "说了", "什么", "和", "跟", "的");

                var sb = new StringBuilder();
                sb.AppendLine($"【osu 聊天】已加入 {channels.Count} 个频道 / 私聊。");

                var picked = new List<(Channel Channel, Message Message)>();

                foreach (var channel in channels)
                {
                    bool channelMatch = filter.Length == 0
                                        || channel.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                        || channel.Users.Any(u => u.Username.Contains(filter, StringComparison.OrdinalIgnoreCase));

                    List<Message> messages;

                    try
                    {
                        messages = channel.Messages.ToList();
                    }
                    catch
                    {
                        continue;
                    }

                    if (filter.Length > 0 && !channelMatch
                        && !messages.Any(m => (m.Sender?.Username ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)
                                              || (m.Content ?? "").Contains(filter, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    int take = filter.Length == 0 ? 2 : 6;

                    foreach (var m in messages.TakeLast(take))
                        picked.Add((channel, m));
                }

                if (picked.Count == 0)
                {
                    sb.AppendLine(filter.Length == 0
                        ? "（频道里还没有消息。）"
                        : $"（没找到和「{filter}」有关的聊天。）");
                    return sb.ToString().TrimEnd();
                }

                var shown = picked
                    .OrderBy(p => p.Message.Timestamp)
                    .TakeLast(24)
                    .ToList();

                foreach (var (channel, message) in shown)
                {
                    string who = message.Sender?.Username ?? "?";
                    string content = Clip((message.Content ?? "").Replace('\n', ' '), 90);
                    string action = message.IsAction ? " *" : "";
                    sb.AppendLine($"- [{channel.Name}] {message.Timestamp.LocalDateTime:MM-dd HH:mm} {who}{action}：{content}");
                }

                if (picked.Count > shown.Count)
                    sb.AppendLine($"（只列最近 {shown.Count} 条；找具体频道 / 人可以说「聊天 名字」。）");

                return sb.ToString().TrimEnd();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[资料] 读 osu 聊天失败");
                return "【osu 聊天】读聊天时出错了。";
            }
        }

        // ==================== 本地谱面列表 ====================

        private sealed record MapEntry(
            Guid SetId,
            string Artist,
            string Title,
            string Difficulty,
            string Mode,
            double Star,
            int Keys,
            double Bpm,
            double LengthMs,
            DateTimeOffset? LastPlayed,
            string Tags);

        private static List<MapEntry>? mapCache;
        private static long mapCacheAt;
        private const double map_cache_ms = 60_000;

        private static List<MapEntry> mapEntries()
        {
            long now = Environment.TickCount64;

            if (mapCache != null && now - mapCacheAt < map_cache_ms)
                return mapCache;

            var list = new List<MapEntry>();

            try
            {
                var manager = GameplayWatcher.ReadMember(SwaetPlugin.Instance.Game, "BeatmapManager") as BeatmapManager;

                if (manager == null)
                    return list;

                foreach (var set in manager.GetAllUsableBeatmapSets())
                {
                    if (set?.Beatmaps == null)
                        continue;

                    foreach (var info in set.Beatmaps)
                    {
                        try
                        {
                            if (info == null)
                                continue;

                            string artist = info.Metadata?.Artist ?? "";
                            string title = info.Metadata?.Title ?? "";
                            string diff = info.DifficultyName ?? "";
                            string mode = info.Ruleset?.ShortName ?? "";

                            // 有些图的 StarRating 是脏数据（实测出现过 720★）；
                            // 统计 / 检索只认 0~20 这个合理区间，避免把列表概览带偏。
                            double star = info.StarRating;

                            if (double.IsNaN(star) || star <= 0 || star > 20)
                                star = 0;

                            list.Add(new MapEntry(
                                set.ID,
                                artist,
                                title,
                                diff,
                                mode,
                                star,
                                (int)Math.Round(info.Difficulty?.CircleSize ?? 0),
                                info.BPM,
                                info.Length,
                                info.LastPlayed,
                                info.Metadata?.Tags ?? ""));
                        }
                        catch
                        {
                            // 单张图读不出来就跳过
                        }
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[资料] 读本地谱面列表失败");
            }

            mapCache = list;
            mapCacheAt = now;
            return list;
        }

        public static string BeatmapDossier(string query)
        {
            try
            {
                var all = mapEntries();

                if (all.Count == 0)
                    return "【谱面列表】读不到本地谱面（BeatmapManager 没拿到 / 还没导入）。";

                string q = (query ?? "").Trim();
                string cleaned = CleanQuery(q, "谱面", "谱库", "图库", "歌库", "列表", "本地", "图", "一张", "找", "推荐",
                                            "有没有", "哪些", "什么", "帮我", "给我", "的", "难度", "曲库");

                var keysMatch = key_re.Match(q);
                int keys = keysMatch.Success ? int.Parse(keysMatch.Groups[1].Value) : 0;

                double starMin = 0, starMax = 0;
                var range = star_range_re.Match(q);

                if (range.Success)
                {
                    starMin = Math.Min(double.Parse(range.Groups[1].Value), double.Parse(range.Groups[2].Value));
                    starMax = Math.Max(double.Parse(range.Groups[1].Value), double.Parse(range.Groups[2].Value));
                }
                else
                {
                    var single = star_single_re.Match(q);

                    if (single.Success)
                    {
                        double center = double.Parse(single.Groups[1].Value);
                        starMin = center - 0.75;
                        starMax = center + 0.75;
                    }
                }

                bool wantUnplayed = q.Contains("没打过", StringComparison.Ordinal)
                                    || q.Contains("未玩", StringComparison.Ordinal)
                                    || q.Contains("没玩过", StringComparison.Ordinal);

                bool wantRecent = q.Contains("最近", StringComparison.Ordinal)
                                  || q.Contains("刚打", StringComparison.Ordinal);

                bool wantHardest = q.Contains("最难", StringComparison.Ordinal)
                                   || q.Contains("最高星", StringComparison.Ordinal);

                bool wantEasiest = q.Contains("最简单", StringComparison.Ordinal)
                                   || q.Contains("最低星", StringComparison.Ordinal);

                // ★ 2026-11-14 真机：本地 1774 张图的 StarRating 全是 0（lazer 还没算），
                //   按星数筛会得到「0 张」，模型又容易把全库总数当成答案。
                //   这里如实告诉她筛不了星数，让她改按键数 / 歌名 / 标签查。
                bool starsLoaded = all.Any(e => e.Star > 0);

                if (starMax > 0 && !starsLoaded)
                {
                    return $"【谱面列表】本地有 {all.Count} 张难度，但**星数还没读出来**（lazer 还没算），"
                           + "所以按星数筛不了。能查的是：歌名 / 谱师 / 键数（4K / 7K）/ 标签 / 最近打。"
                           + "别把全库总数当成「符合条件的数量」报给他。";
                }

                string pattern = "";

                // ⚠️ 必须用 cleaned，不能用原句：原句里的「谱面」自带一个「面」，
                //    会把所有谱面查询误判成 LN（面）并强制要求标签命中。
                if (cleaned.Contains("叠", StringComparison.Ordinal) || cleaned.Contains("jack", StringComparison.OrdinalIgnoreCase))
                    pattern = "jack";
                else if (cleaned.Contains("长条", StringComparison.Ordinal) || cleaned.Contains("ln", StringComparison.OrdinalIgnoreCase)
                         || cleaned.Contains("面", StringComparison.Ordinal))
                    pattern = "ln";
                else if (cleaned.Contains("切", StringComparison.Ordinal) || cleaned.Contains("stream", StringComparison.OrdinalIgnoreCase))
                    pattern = "stream";
                else if (cleaned.Contains("tech", StringComparison.OrdinalIgnoreCase) || cleaned.Contains("技", StringComparison.Ordinal))
                    pattern = "tech";
                else if (cleaned.Contains("双押", StringComparison.Ordinal) || cleaned.Contains("jump", StringComparison.OrdinalIgnoreCase))
                    pattern = "jump";

                bool summaryOnly = cleaned.Length == 0
                                   || q.Contains("多少张", StringComparison.Ordinal)
                                   || q.Contains("几张", StringComparison.Ordinal)
                                   || q.Contains("统计", StringComparison.Ordinal)
                                   || q.Contains("概览", StringComparison.Ordinal)
                                   || q.Contains("列表", StringComparison.Ordinal);

                if (summaryOnly && !wantUnplayed && !wantRecent && !wantHardest && !wantEasiest
                    && keys == 0 && starMax == 0 && pattern.Length == 0)
                    return BeatmapSummary(all);

                // 星数 / 键数 / 键型词已经从结构化条件里解析过了，不能再当歌名关键词；
                // 否则「6星 4K 叠」会变成三个必须同时出现在标题里的词，永远搜不到。
                string search = cleaned;

                search = star_range_re.Replace(search, " ");
                search = star_single_re.Replace(search, " ");
                search = key_re.Replace(search, " ");

                foreach (string word in new[] { "叠", "纵连", "长条", "面", "切", "技", "双押",
                                                 "jack", "ln", "stream", "tech", "jump",
                                                 "最近", "刚打", "没打过", "未玩", "没玩过",
                                                 "最难", "最高星", "最简单", "最低星" })
                    search = search.Replace(word, " ", StringComparison.OrdinalIgnoreCase);

                var terms = search
                    .Split(new[] { ' ', '\t', ',', '，', '、', ';', '；', '。', '？', '?', '!', '！' },
                           StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.Trim())
                    .Where(t => t.Length > 0)
                    .Distinct()
                    .ToList();

                bool Matches(MapEntry e, bool usePattern)
                {
                    // 4K / 7K 是 mania 的键数；osu 的 CS4 不能算成 4K 图。
                    if (keys > 0 && (e.Mode != "mania" || e.Keys != keys))
                        return false;

                    if (starMax > 0 && (e.Star <= 0 || e.Star < starMin || e.Star > starMax))
                        return false;

                    if (wantUnplayed && e.LastPlayed != null)
                        return false;

                    if (usePattern && pattern.Length > 0 && !TagMatches(e.Tags, e.Title, e.Difficulty, pattern))
                        return false;

                    if (terms.Count > 0)
                    {
                        string haystack = (e.Artist + " " + e.Title + " " + e.Difficulty + " " + e.Tags).ToLowerInvariant();

                        if (!terms.All(t => haystack.Contains(t.ToLowerInvariant())))
                            return false;
                    }

                    return true;
                }

                var baseFiltered = all.Where(e => Matches(e, usePattern: false)).ToList();
                var filtered = pattern.Length > 0
                    ? baseFiltered.Where(e => Matches(e, usePattern: true)).ToList()
                    : baseFiltered;

                bool patternFallback = false;

                // 谱师大多不写「叠」这种标签；标签没命中时不能直接说没有，
                // 先按星数 / 键数 / 歌名给候选，再说明“键型标签没写”。
                if (pattern.Length > 0 && filtered.Count == 0 && baseFiltered.Count > 0)
                {
                    filtered = baseFiltered;
                    patternFallback = true;
                }

                if (filtered.Count == 0)
                    return BeatmapSummary(all) + "\n（没找到符合「" + Clip(q, 40) + "」的图；可以换个关键词 / 星数 / 键数。）";

                IEnumerable<MapEntry> sorted = filtered;

                if (wantHardest)
                    sorted = sorted.OrderByDescending(e => e.Star);
                else if (wantEasiest)
                    sorted = sorted.OrderBy(e => e.Star);
                else if (wantRecent)
                    sorted = sorted.OrderByDescending(e => e.LastPlayed ?? DateTimeOffset.MinValue);
                else
                {
                    sorted = sorted
                        .OrderByDescending(e => terms.Count == 0 ? 0 : terms.Count(t =>
                            (e.Artist + " " + e.Title + " " + e.Difficulty + " " + e.Tags)
                            .Contains(t, StringComparison.OrdinalIgnoreCase)))
                        .ThenByDescending(e => e.LastPlayed ?? DateTimeOffset.MinValue)
                        .ThenByDescending(e => e.Star);
                }

                var top = sorted.Take(15).ToList();

                var sb = new StringBuilder();
                sb.AppendLine($"【谱面列表·筛选结果】符合「{Clip(q, 36)}」的 {filtered.Count} 张"
                              + $"（全库 {all.Count} 张，**别把全库总数当成答案**），列前 {top.Count}：");

                foreach (var e in top)
                {
                    string played = e.LastPlayed is { } lp ? $"打过 {lp.LocalDateTime:MM-dd}" : "没打过";
                    sb.AppendLine($"- {e.Artist} - {e.Title} [{e.Difficulty}]｜{e.Mode} {e.Star:F2}★ "
                                  + $"{e.Keys}K {e.Bpm:F0}BPM {Time(e.LengthMs)}｜{played}");
                }

                if (filtered.Count > top.Count)
                    sb.AppendLine($"（只列前 {top.Count} 张；加星数 / 键数 / 歌名 / 标签可以缩小范围。）");

                if (patternFallback)
                    sb.AppendLine("（谱师标签里没看出「" + pattern + "」，先按星数 / 键数 / 歌名给你列；"
                                  + "要确认键型得看这张图的键型分析。）");

                return sb.ToString().TrimEnd();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[资料] 检索谱面列表失败");
                return "【谱面列表】检索谱面时出错了。";
            }
        }

        private static string BeatmapSummary(List<MapEntry> all)
        {
            var stars = all.Where(e => e.Star > 0).Select(e => e.Star).ToList();
            var modes = all.GroupBy(e => string.IsNullOrWhiteSpace(e.Mode) ? "?" : e.Mode)
                           .Select(g => $"{g.Key} {g.Count()}")
                           .ToList();

            int played = all.Count(e => e.LastPlayed != null);
            int fourK = all.Count(e => e.Mode == "mania" && e.Keys == 4);
            int sevenK = all.Count(e => e.Mode == "mania" && e.Keys == 7);

            var sb = new StringBuilder();
            sb.AppendLine($"【谱面列表】共 {all.Count} 张难度 / {all.Select(e => e.SetId).Distinct().Count()} 个谱面集"
                          + $"（{string.Join("，", modes)}）。");

            if (stars.Count > 0)
                sb.AppendLine($"星数 {stars.Min():F2}★ ~ {stars.Max():F2}★；4K {fourK} 张 / 7K {sevenK} 张；"
                              + $"打过 {played} 张，没打过 {all.Count - played} 张。");

            var recent = all.Where(e => e.LastPlayed != null)
                            .OrderByDescending(e => e.LastPlayed)
                            .Take(5)
                            .ToList();

            if (recent.Count > 0)
                sb.AppendLine("最近打过：" + string.Join("；", recent.Select(e =>
                    $"{e.Artist} - {e.Title} [{e.Difficulty}] {e.Star:F2}★（{e.LastPlayed!.Value.LocalDateTime:MM-dd}）")));

            return sb.ToString().TrimEnd();
        }

        private static bool TagMatches(string tags, string title, string difficulty, string pattern)
        {
            string haystack = (tags + " " + title + " " + difficulty).ToLowerInvariant();

            return pattern switch
            {
                "jack" => haystack.Contains("jack", StringComparison.Ordinal)
                          || haystack.Contains("纵连", StringComparison.Ordinal)
                          || haystack.Contains("叠", StringComparison.Ordinal),
                "ln" => haystack.Contains("ln", StringComparison.Ordinal)
                        || haystack.Contains("long note", StringComparison.Ordinal)
                        || haystack.Contains("长条", StringComparison.Ordinal),
                "stream" => haystack.Contains("stream", StringComparison.Ordinal)
                            || haystack.Contains("切", StringComparison.Ordinal),
                "tech" => haystack.Contains("tech", StringComparison.Ordinal)
                          || haystack.Contains("技", StringComparison.Ordinal),
                "jump" => haystack.Contains("jump", StringComparison.Ordinal)
                          || haystack.Contains("双押", StringComparison.Ordinal),
                _ => true,
            };
        }

        private static string Time(double ms)
        {
            if (ms <= 0)
                return "0:00";

            var t = TimeSpan.FromMilliseconds(ms);
            return $"{(int)t.TotalMinutes}:{t.Seconds:00}";
        }

        // ==================== 和主人的聊天记录 ====================

        public static string MemoryChatDossier(SwaetMemory? memory, string query)
        {
            if (memory == null)
                return "";

            string filter = CleanQuery(query, "聊天", "记录", "消息", "最近", "说过", "和你", "和你聊", "和", "跟", "的");

            var source = memory.Transcript
                               .Where(m => !m.IsScene && !string.IsNullOrWhiteSpace(m.Content))
                               .ToList();

            if (source.Count == 0)
                return "【你和主人的聊天记录】本地记录还是空的。";

            var matches = filter.Length == 0
                ? source.TakeLast(10).ToList()
                : source.Where(m => m.Content.Contains(filter, StringComparison.OrdinalIgnoreCase))
                        .TakeLast(10)
                        .ToList();

            if (matches.Count == 0)
                return $"【你和主人的聊天记录】没找到带「{filter}」的聊天。";

            var sb = new StringBuilder();
            sb.AppendLine("【你和主人的聊天记录（本地记忆）】");

            foreach (var m in matches)
            {
                string when = m.AtMs > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(m.AtMs).LocalDateTime.ToString("MM-dd HH:mm")
                    : "";

                sb.AppendLine($"- {(m.IsUser ? "主人" : "你")}{(when.Length > 0 ? $"（{when}）" : "")}：{Clip(m.Content.Replace('\n', ' '), 90)}");
            }

            return sb.ToString().TrimEnd();
        }

        // ==================== 小工具 ====================

        private static string CleanQuery(string? query, params string[] stopwords)
        {
            if (string.IsNullOrWhiteSpace(query))
                return "";

            string q = query!.Trim();

            foreach (string stop in stopwords)
                q = q.Replace(stop, " ", StringComparison.OrdinalIgnoreCase);

            q = Regex.Replace(q, @"\s+", " ").Trim();
            q = q.Trim('，', ',', '。', '！', '!', '？', '?', '～', '~');

            return q;
        }

        private static string Clip(string text, int max)
            => text.Length <= max ? text : text[..max] + "…";
    }
}
