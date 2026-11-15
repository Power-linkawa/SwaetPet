using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using osu.Game.Extensions;
using osu.Game.Online;
using osu.Game.Online.API;
using osu.Game.Rulesets;
using osu.Game.Users;

namespace SwaetPet
{
    /// <summary>
    /// 读取 lazer 当前登录账号的数据（pp / 排名 / 准度 / 游玩次数…），
    /// 让她知道"主人是什么水平的人"，说话能对上号。
    ///
    /// ⚠️ 2026.921 这一版 **不能**再从 <c>APIUser.Statistics</c> 拿数据了：
    /// 那条路已经被 <see cref="LocalUserStatisticsProvider"/> 取代 ——
    /// 它按规则集缓存 <see cref="UserStatistics"/>，只有「经典规则集」(osu/taiko/fruits/mania)
    /// 才拿得到，第三方规则集调用 RefetchStatistics 会直接抛异常。
    ///
    /// 所以流程是：
    ///   1. 先问缓存 <see cref="LocalUserStatisticsProvider.GetStatisticsFor"/>；
    ///   2. 没有就 <see cref="LocalUserStatisticsProvider.RefetchStatistics"/> 拉一次（异步，回来再更新画像）；
    ///   3. 全程 try-catch，读不到就当作没有，绝不把插件搞崩。
    /// </summary>
    public static class PlayerProfile
    {
        private static string lastLoggedUsername = string.Empty;

        /// <summary>上一次打进日志的画像，避免统计事件多次触发时刷屏。</summary>
        private static string lastLoggedProfile = string.Empty;

        /// <summary>按优先级尝试的规则集：当前模式 → mania → osu。</summary>
        private static IEnumerable<RulesetInfo> candidates(RulesetStore? store, RulesetInfo? current)
        {
            var seen = new HashSet<string>();

            foreach (string shortName in new[] { current?.ShortName, "mania", "osu", "taiko", "fruits" })
            {
                if (string.IsNullOrEmpty(shortName) || !seen.Add(shortName!))
                    continue;

                RulesetInfo? info = null;

                try
                {
                    info = store?.GetRuleset(shortName!);
                }
                catch
                {
                    // 忽略
                }

                if (info != null)
                    yield return info;
            }
        }

        /// <summary>
        /// 生成账号画像。拿不到数据时返回空串。
        /// </summary>
        /// <param name="current">当前选中的模式（可为 null）。</param>
        /// <param name="stats">lazer 的本地账号统计服务（可为 null）。</param>
        /// <param name="api">API 访问器，用来读昵称（可为 null）。</param>
        /// <param name="store">已加载的模式列表（可为 null）。</param>
        /// <param name="onUpdated">统计数据异步拉回来之后的回调（可能稍后才触发）。</param>
        /// <param name="allowFetch">缓存里没有时，是否主动向服务器拉一次。</param>
        public static string Describe(RulesetInfo? current, LocalUserStatisticsProvider? stats, IAPIProvider? api,
                                      RulesetStore? store, Action<string>? onUpdated = null, bool allowFetch = false)
        {
            try
            {
                string username = readUsername(api);

                if (!string.IsNullOrEmpty(username) && username != lastLoggedUsername)
                {
                    lastLoggedUsername = username;
                    SwaetLog.Log($"读到登录账号：{username}");
                }

                if (stats == null)
                {
                    SwaetLog.Warn("拿不到 LocalUserStatisticsProvider，账号数据不可用");
                    return username;
                }

                var rulesetList = candidates(store, current).ToList();

                // 1) 缓存里有就直接用
                foreach (var ruleset in rulesetList)
                {
                    UserStatistics? cached = safeGetStatistics(stats, ruleset);

                    if (cached != null)
                    {
                        string text = format(username, ruleset, cached, api);

                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            if (text != lastLoggedProfile)
                            {
                                lastLoggedProfile = text;
                                SwaetLog.Log($"[{ruleset.ShortName}] {text}");
                            }

                            return text;
                        }
                    }
                }

                // 2) 缓存里没有：拉一次（异步），回来再更新画像
                if (allowFetch)
                {
                    foreach (var ruleset in rulesetList.Where(r => safeIsLegacy(r)))
                    {
                        try
                        {
                            stats.RefetchStatistics(ruleset, _ => SwaetPlugin.Instance.Post(() =>
                            {
                                try
                                {
                                    UserStatistics? fresh = safeGetStatistics(stats, ruleset);
                                    if (fresh == null)
                                        return;

                                    string text = format(username, ruleset, fresh, api);
                                    if (!string.IsNullOrWhiteSpace(text))
                                        onUpdated?.Invoke(text);
                                }
                                catch (Exception e)
                                {
                                    SwaetLog.Warn(e, "处理账号统计数据失败");
                                }
                            }));

                            SwaetLog.Log($"已请求 {ruleset.ShortName} 的账号统计数据");
                            break;
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, $"请求 {ruleset.ShortName} 统计数据失败（换下一个模式）");
                        }
                    }
                }

                // 至少把昵称带回去
                return username;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "读取账号数据失败");
                return "";
            }
        }

        private static UserStatistics? safeGetStatistics(LocalUserStatisticsProvider stats, RulesetInfo ruleset)
        {
            try
            {
                return stats.GetStatisticsFor(ruleset);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, $"读取 {ruleset.ShortName} 统计数据失败");
                return null;
            }
        }

        private static bool safeIsLegacy(RulesetInfo ruleset)
        {
            try
            {
                return ruleset.IsLegacyRuleset();
            }
            catch
            {
                return false;
            }
        }

        private static string readUsername(IAPIProvider? api)
        {
            try
            {
                return api?.LocalUser.Value?.Username ?? "";
            }
            catch
            {
                return "";
            }
        }

        /// <summary>把 <see cref="UserStatistics"/> 拼成人话。</summary>
        private static string format(string username, RulesetInfo ruleset, UserStatistics s, IAPIProvider? api)
        {
            var sb = new StringBuilder();

            if (!string.IsNullOrWhiteSpace(username))
                sb.Append($"昵称 {username}");

            if (!string.IsNullOrWhiteSpace(ruleset.ShortName) && ruleset.ShortName != "osu")
                sb.Append($"（{ruleset.Name}）");

            var parts = new List<string>();

            double pp = (double)(s.PP ?? 0);

            if (pp > 0)
                parts.Add($"pp {pp:N0}");

            // ★ 2026-11-08：谱面列表里「Recommended」那个星数不是另一份档案，
            //   就是拿这个模式的 pp 按官网同一个公式算出来的：
            //   mania / osu / fruits = pp^0.4 * 0.195，taiko = pp^0.35 * 0.27。
            //   以前她的账号块里只有 pp，没有这个派生值，于是被问到时只能说「我这里没有」。
            if (pp > 0)
            {
                double recommended = ruleset.ShortName == "taiko"
                    ? Math.Pow(pp, 0.35) * 0.27
                    : Math.Pow(pp, 0.4) * 0.195;

                parts.Add($"推荐难度 {recommended:F2}★");
            }

            if (s.GlobalRank.HasValue)
            {
                string rank = s.GlobalRank.Value > 0 ? $"#{s.GlobalRank.Value:N0}" : "无排名";
                parts.Add($"全球排名 {rank}");
            }

            if (s.CountryRank.HasValue && s.CountryRank.Value > 0)
                parts.Add($"国内排名 #{s.CountryRank.Value:N0}");

            // ★ 2026-11-08：mania 的 4K / 7K 排名是单独的 variant，不在总体 GlobalRank 里。
            //   以前他问「4K 模式呢」她只能答「只有综合排名」；现在把两个 variant 都带上。
            if (s.Variants != null)
            {
                foreach (var v in s.Variants)
                {
                    if (v == null)
                        continue;

                    string label = v.VariantType switch
                    {
                        UserStatistics.RulesetVariant.FourKey => "4K",
                        UserStatistics.RulesetVariant.SevenKey => "7K",
                        _ => string.IsNullOrWhiteSpace(v.Mode) ? "variant" : v.Mode,
                    };

                    var bits = new List<string>();

                    if (v.PP > 0)
                        bits.Add($"pp {v.PP:N0}");

                    if (v.GlobalRank is int g && g > 0)
                        bits.Add($"全球 #{g:N0}");

                    if (v.CountryRank is int c && c > 0)
                        bits.Add($"国内 #{c:N0}");

                    if (bits.Count > 0)
                        parts.Add($"{label} " + string.Join(" / ", bits));
                }
            }

            // ★ 2026-11-08：好友数在本地登录状态里（不是截图、不是谱面数据）。
            string social = socialOf(api);

            if (social.Length > 0)
                parts.Add(social);

            if (s.Accuracy > 0)
            {
                // 不同规则集 / 接口版本给的准度有的是 0~1 的比例、有的已经是 0~100，统一归一成百分比
                double acc = s.Accuracy <= 1 ? s.Accuracy * 100 : s.Accuracy;
                parts.Add($"acc {acc:F2}%");
            }

            if (s.PlayCount > 0)
                parts.Add($"打了 {s.PlayCount:N0} 次");

            if (s.PlayTime.HasValue && s.PlayTime.Value > 0)
                parts.Add($"时长 {s.PlayTime.Value / 3600.0:F1} 小时");

            if (s.Level.Current > 0)
                parts.Add($"等级 {s.Level.Current}");

            if (s.MaxCombo > 0)
                parts.Add($"最高连 {s.MaxCombo:N0}");

            if (s.TotalScore > 0)
                parts.Add($"总分 {s.TotalScore:N0}");

            if (parts.Count > 0)
            {
                if (sb.Length > 0)
                    sb.Append('，');
                sb.Append(string.Join("，", parts));
            }

            if (sb.Length == 0)
                return "";

            if (!s.IsRanked && parts.Count > 0)
                sb.Append("（未上榜）");

            return sb.ToString();
        }

        /// <summary>
        /// 好友 / 粉丝数。好友列表挂在 <see cref="ILocalUserState"/> 上（登录后才会填），
        /// 未登录或还没拉回来时返回空串 —— 不能把「还没加载」说成「0 个好友」。
        /// </summary>
        private static string socialOf(IAPIProvider? api)
        {
            try
            {
                if (api == null || !api.IsLoggedIn)
                    return "";

                var state = api.LocalUserState;

                if (state?.Friends == null)
                    return "";

                int friends = state.Friends.Count;
                int followers = api.LocalUser.Value?.FollowerCount ?? 0;

                if (friends <= 0 && followers <= 0)
                    return "";

                return followers > 0
                    ? $"好友 {friends} 个，粉丝 {followers}"
                    : $"好友 {friends} 个";
            }
            catch
            {
                return "";
            }
        }
    }
}
