using System;
using System.Threading;
using System.Threading.Tasks;

namespace SwaetPet
{
    /// <summary>
    /// 把「她自己想查的东西」真正执行掉（2026-11-14）。
    ///
    /// 这里只负责**取资料**，不替她写答案：
    ///   • web_search：联网检索，返回标题 / 摘要 / 链接 + 搜索后端已经归纳好的答案；
    ///   • fetch：打开搜索结果里的网页看正文；
    ///   • local_info：账号 / 好友 / 聊天 / 谱面列表 / 当前图 / 曲库（走更新线程）；
    ///   • look：这一轮没有截图通道，如实告诉她看不到，别硬编。
    /// </summary>
    public sealed class SwaetToolbox
    {
        private readonly SwaetConfig config;
        private readonly SwaetMemory? memory;
        private readonly string question;
        private readonly Func<SwaetMemory?, string, CancellationToken, Task<string>> localInfo;

        public SwaetToolbox(SwaetConfig config, SwaetMemory? memory, string question,
                            Func<SwaetMemory?, string, CancellationToken, Task<string>> localInfo)
        {
            this.config = config;
            this.memory = memory;
            this.question = question;
            this.localInfo = localInfo;
        }

        public async Task<string> RunAsync(SwaetToolCall call, CancellationToken token)
        {
            switch (call.Kind)
            {
                case "search":
                    return await SearchAsync(call.Arg, token).ConfigureAwait(false);

                case "fetch":
                    SwaetLog.Log($"[工具] 她要打开网页：{call.Arg}");
                    return await SwaetWeb.FetchAsync(call.Arg, token).ConfigureAwait(false);

                case "info":
                {
                    SwaetLog.Log($"[工具] 她要查本地资料：{call.Arg}");
                    string block = await localInfo(memory, call.Arg, token).ConfigureAwait(false);

                    if (string.IsNullOrWhiteSpace(block))
                        return $"（本地没有查到「{call.Arg}」相关的资料。）";

                    SwaetLog.Log($"[工具] 本地资料「{call.Arg}」→ {block.Length} 字：{block.Split('\n')[0]}");
                    return block;
                }

                case "look":
                    return "（这一轮没有截图通道，看不到屏幕；先按手里已有的信息回答，别编画面。）";

                default:
                    return $"（不认识的工具：{call.Kind}）";
            }
        }

        private async Task<string> SearchAsync(string query, CancellationToken token)
        {
            if (!config.WebSearchEnabled)
            {
                SwaetLog.Log("[工具] 她想联网查，但设置里关掉了");
                return "（联网搜索没打开；只能按手里已有的信息回答，或者如实说查不了。）";
            }

            SwaetLog.Log($"[工具] 她自己决定联网查：{query}");

            // 同一个查询 3 分钟内不重复发请求（省时间也省 token）
            string? cached = SwaetWeb.Cached(query);

            if (cached != null)
            {
                SwaetLog.Log($"[工具] 查「{query}」命中 3 分钟缓存");
                return cached;
            }

            var found = await SwaetWeb.SearchAsync(config, query, token, question).ConfigureAwait(false);

            SwaetLog.Log($"[工具] 查「{query}」→ {found.Provider} {found.Hits.Count} 条"
                         + (found.Answer.Length > 0 ? "（带 AI 归纳答案）" : "")
                         + $"（{found.Error ?? "正常"}）");

            string block = SwaetWeb.Format(query, found.Hits, found.Provider, found.Error, found.Answer);
            SwaetWeb.Remember(query, block);
            return block;
        }
    }
}
