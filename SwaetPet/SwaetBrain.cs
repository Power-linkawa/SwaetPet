using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SwaetPet
{
    /// <summary>负责「什么时候说话、说什么」：调用 AI、处理冷却、更新好感度。</summary>
    public class SwaetBrain
    {
        private readonly SwaetConfig config;

        /// <summary>把回调切回游戏更新线程（传 OsuGame.Schedule 进来）。</summary>
        private readonly Action<Action> post;

        private DeepSeekClient client;
        private CancellationTokenSource? pending;

        /// <summary>每次新聊天 / 撤回都会 +1；旧请求回来时用它确认「这还是不是当前这一轮」。</summary>
        private long chatGeneration;
        private long lastCommentTick;
        private bool keyHintShown;

        /// <summary>上一次已经评过的结算（歌 + 成绩指纹）；同一个指纹在窗口内不再评第二遍。</summary>
        private string lastFinishKey = "";
        private long lastFinishAt;

        /// <summary>上一次因为「他让她看屏幕」而截图的时间（环境毫秒），用来限流（15 秒内不重复截）。</summary>
        private long lastChatLookAt = -60_000;

        public SwaetBrain(SwaetConfig config, Action<Action> post)
        {
            this.config = config;
            this.post = post;
            client = new DeepSeekClient(config);

            // ★ 2026-11-22（用户：「可以永久持续」）：规矩存在 config 里，Brain 一建就装进来。
            SwaetRules.Initialize(config);
        }

        /// <summary>配置改了就重建客户端（比如刚填了 API Key）。</summary>
        public void Reload()
        {
            client = new DeepSeekClient(config);

            // ★ 2026-11-22：关系一起带进她的状态（启动 / 改设置都会走这里）
            SwaetMind.SetFavor(config.Favor);
        }

        private bool busy;

        public bool Busy
        {
            get => busy;
            private set
            {
                if (value && !busy)
                    busySince = Environment.TickCount64;

                if (!value)
                    busySince = 0;

                busy = value;
            }
        }

        private long busySince;

        /// <summary>已经「正在想」多久（毫秒；不忙就是 0）。哨兵用它判断卡死。</summary>
        public long BusyMs => Busy ? Math.Max(0, Environment.TickCount64 - busySince) : 0;

        /// <summary>哨兵用：卡死时把 Busy 放掉，让下一句能正常回。</summary>
        public void ResetBusy()
        {
            Busy = false;
            busySince = 0;
        }

        /// <summary>撤回消息时取消还在路上的回复，避免旧回答落到回退后的对话里。</summary>
        public void CancelPending()
        {
            pending?.Cancel();
            pending = null;
            chatGeneration++;
            Busy = false;
        }

        /// <summary>本局已经评论过几次（每局开始时由监视器清零）。</summary>
        private int commentsThisPlay;
        private bool commentBudgetLogged;

        /// <summary>
        /// 评论（打图/选歌/读图）的温度上限。
        /// 这类「一次性生成、没人给它兜底」的句子最容易出胡话，所以宁可比聊天保守一点。
        /// </summary>
        private const double read_comment_temperature_cap = 1.0;

        private bool temperatureCapLogged;

        /// <summary>聊天温度上限的提示只打一次（聊天以前用玩家设置，2026-10-02 起也压到上限）。</summary>
        private bool chatTemperatureCapLogged;

        /// <summary>新的一局开始了：评论计数清零。</summary>
        public void ResetPlayCounter()
        {
            commentsThisPlay = 0;
            commentBudgetLogged = false;
        }

        /// <summary>
        /// 把「因为聊主人的事而压着的结算评价」补上（话题结束、或者他转回游戏时调用）。
        /// 压太久的（&gt;3 分钟）就不要了 —— 事后再翻旧账比不说更怪。
        /// </summary>
        private void releaseHeldScene()
        {
            if (heldScene == null)
                return;

            // 话题锁还没解（即使他已经 45 秒没说话，个人话题的锁是 3 分钟）→ 继续压着。
            if (SwaetTopic.Locked)
                return;

            // ★ 2026-11-07：他还在聊的时候不补。等这一轮真的安静下来再补，
            //   否则「聊完了」这句话本身就会打断他。
            if (SwaetSituation.ConversationActive())
                return;

            var scene = heldScene;
            heldScene = null;
            bool becauseOfConversation = heldForConversation;
            heldForConversation = false;

            if (Environment.TickCount64 - heldAt > 180_000)
            {
                SwaetLog.Log("[话题] 压着的那条结算评价放太久了（>3 分钟）→ 不补了，免得翻旧账");
                return;
            }

            SwaetLog.Log(becauseOfConversation
                ? "[场景] 他这一轮聊完了 → 把刚才压着的结算评价补上"
                : "[话题] 主人的事聊完了 → 把刚才压着的结算评价补上");

            Comment(scene, force: true);
        }

        /// <summary>由 <see cref="SwaetIdle"/> 每秒调一次：聊完且安静了，把压着的结算评价补上。</summary>
        public void ReleaseHeldSceneIfQuiet() => releaseHeldScene();

        /// <summary>因为「正在聊主人的事」而被压着的结算评价（话题结束后补上）。</summary>
        private SwaetScene? heldScene;

        /// <summary>上面那条是什么时候压下的（超过 3 分钟就不要了，避免忽然翻旧账）。</summary>
        private long heldAt;

        /// <summary>这轮话题里"因为话题锁被打回"的日志只打一次，别刷屏。</summary>
        private bool topicBlockedLogged;

        /// <summary>「他要求过别说话 / 别提游戏」导致评论被挡下的日志只打一次。</summary>
        private bool requestBlockedLogged;

        /// <summary>后台暂停自动评论的日志只打一次，别每个事件刷一行。</summary>
        private bool backgroundBlockLogged;

        /// <summary>「他还在跟你说话」导致自动评论被挡下的日志只打一次。</summary>
        private bool conversationBlockedLogged;

        /// <summary>压着的结算评价是因为「他还在聊」，而不是因为话题锁。</summary>
        private bool heldForConversation;

        /// <summary>
        /// **她要不要开口**。
        ///
        /// ★ 2026-11-22（用户：「去除游戏中触发式的、定式回答」）：
        ///   以前打图事件一发生就直接 <see cref="Comment"/>，等于代码替她决定「现在必须说一句」，
        ///   再把一句写好的场景模板塞给模型 —— 所以她像在按表回话。
        ///   现在事件先变成她的一次经历（<see cref="SwaetMind.Observe"/>），
        ///   说 / 不说由她自己判（<see cref="SwaetMind.WantsToSpeak"/>）。
        ///   **不说也是正常结果**：她可能正犯困、刚说过、或者这一下对她没什么分量。
        /// </summary>
        /// <param name="force">设置里的调试 / 试听，绕过她自己的判断。</param>
        /// <returns>她这次真的开口了没有（定时器据此决定下一次什么时候再问她）。</returns>
        public bool Consider(SwaetScene scene, bool force = false, bool interactive = false, string? imageDataUrl = null)
        {
            if (!config.Enabled)
                return false;

            SwaetMind.Tick(inGameplay: SwaetPlugin.Instance.Watcher?.InGameplay == true);

            if (!force)
            {
                SwaetMind.Observe(scene);

                if (!SwaetMind.WantsToSpeak(scene, out string why))
                {
                    SwaetLog.Log($"[念头] {scene.Type} 这次没开口（{why}）");
                    return false;
                }

                SwaetLog.Log($"[念头] {scene.Type} 想开口（{why}）");
            }
            else
            {
                SwaetLog.Log($"[念头] {scene.Type} 由设置强制开口");
            }

            Comment(scene, force: force, interactive: interactive, imageDataUrl: imageDataUrl);
            return true;
        }

        /// <param name="force">跳过冷却。</param>
        /// <param name="interactive">
        /// 交互类（摸头）：不受「打图静音」「每局次数上限」限制，也不计入每局次数 ——
        /// 这是主人主动来碰她，不该被游戏状态吞掉。
        /// </param>
        public void Comment(SwaetScene scene, bool force = false, bool interactive = false, string? imageDataUrl = null)
        {
            if (!config.Enabled)
                return;

            // ★ 2026-11-22：她经历的事先落到她自己的状态里（精力 / 念头 / 想不想说话）。
            //   同一条 scene 只记一次（Consider 里已经 Observe 过），不会重复加戏。
            SwaetMind.Observe(scene);

            // ★ 用户 2026-10-31：「每句对话和行为都要登记」——
            //   连被冷却 / 安静 / 后台挡下的**行为尝试**也要记进短期记忆；
            //   之前这一步在冷却之后，被挡下的评论就没有记录。
            SwaetPlugin.Instance.Memory?.AddScene(Persona.BuildSceneRecord(scene));

            // ★ 后台不烧 token：osu! 不在前台时，主动评论 / 读图 / 结算评价全部停。
            //   主人主动来碰她（interactive）不算；他主动聊天走 Chat，也不受影响。
            if (!interactive && SwaetPresence.AutoPaused)
            {
                if (!backgroundBlockLogged)
                {
                    backgroundBlockLogged = true;
                    SwaetLog.Log("[后台] 自动评论被暂停（osu! 不在前台）→ 这次不花 token");
                }

                return;
            }

            backgroundBlockLogged = false;

            // ★ 用户 2026-10-24 第 1 条：他刚要求「别说话 / 别提游戏」→
            //   她**主动**的评论先停（他自己来找她说话不算，那条走 Chat）。
            //   ★ 2026-11-22：永久规矩里写死的「什么时候别开口」也在这里挡。
            if (!interactive && (SwaetRequest.BlocksComments || SwaetRules.SilencesComments || SwaetBehavior.BlocksProactive))
            {
                if (!requestBlockedLogged)
                {
                    requestBlockedLogged = true;
                    SwaetLog.Log("[任务] 他要求过「别说话 / 别提游戏 / 别主动开口」→ 这期间的主动评论先停"
                                 + (SwaetRequest.QuietMinutesLeft > 0 ? $"（还剩 {SwaetRequest.QuietMinutesLeft} 分钟）" : ""));
                }

                return;
            }

            requestBlockedLogged = false;

            // ★ 话题锁（用户 2026-10-03）：「刚和她说完心情不好她马上开始谈图的数据」——
            //   正在聊主人的事时，**暂停一切游戏数据评价**：打图的连击/miss/准度、结算评价、
            //   选歌闲聊、读图评论**全都走这个方法**，所以挡在这里就够了。
            //   结算评价**先压着**（不丢），话题一结束就补上（最多压 3 分钟）。
            if (!interactive)
            {
                if (SwaetTopic.Locked)
                {
                    if (scene.Type == "finish")
                    {
                        heldScene = scene;
                        heldAt = Environment.TickCount64;

                        SwaetLog.Log($"[话题] 正在聊主人的事（「{SwaetTopic.Label}」）→ 结算评价先压着不报，"
                                     + $"话题结束后再补（还剩 {SwaetTopic.RemainingMs / 1000.0:F0} 秒）");
                    }
                    else if (!topicBlockedLogged)
                    {
                        topicBlockedLogged = true;
                        SwaetLog.Log($"[话题] 正在聊主人的事（「{SwaetTopic.Label}」）→ 这次的游戏评论不说了"
                                     + "（连击 / miss / 准度 / 选歌 / 读图一律暂停，等他先说自己的事）");
                    }

                    return;
                }

                topicBlockedLogged = false;
                releaseHeldScene();
            }

            // 「安静一会儿」：只停她自己主动说的话（主人来搭话、摸她头照旧有反应）
            if (!ShouldSpeak(interactive))
            {
                if (!quietBlockedLogged)
                {
                    quietBlockedLogged = true;
                    SwaetLog.Log($"[指令] 还在安静期（还剩 {QuietMinutesLeft} 分钟），这期间她自己不开口");
                }

                return;
            }

            if (!IsQuiet)
                quietBlockedLogged = false;

            // 交互类评论（摸头这种主人主动来碰她的）不受打图静音和每局次数限制
            if (!interactive)
            {
                // 静音：打图时不吐槽（聊天不受影响）
                if (config.MuteDuringGameplay)
                    return;

                // 每局次数上限：
                //   • 主人在设置里写了正数 → 按他的；
                //   • 0（不限）→ 按谱面长度算（短图 1~2 条，长图最多 8 条）。
                // 结算是这一局最重要的一条，不受上限挡。
                int commentCap = config.MaxCommentsPerPlay;
                bool isFinishScene = scene.Type == "finish";

                if (commentCap <= 0)
                {
                    var gameplay = SwaetPlugin.Instance.Watcher;

                    if (gameplay?.InGameplay == true)
                    {
                        commentCap = SwaetCommentBudget.ForMap(gameplay.MapLengthSeconds);

                        if (commentCap > 0 && !commentBudgetLogged)
                        {
                            commentBudgetLogged = true;
                            SwaetLog.Log($"[打图] 本局评论预算 {commentCap} 条"
                                         + $"（谱面 {gameplay.MapLengthSeconds:F0}s，约每 {SwaetCommentBudget.SecondsPerComment:F0}s 一条）");
                        }
                    }
                }

                if (!isFinishScene && commentCap > 0 && commentsThisPlay >= commentCap)
                    return;
            }

            long now = Environment.TickCount64;

            // 自动评论是低频路径，这里直接重算一次，别被 500ms 缓存里“他还没开口”的旧状态骗到。
            SwaetSituation.Invalidate();

            // ★ 2026-11-07 真机截图：他正在聊「pp 图」的概念，屏幕里突然冒出一句
            //   「中间这段挺密的，你手还跟得上……」——数据没错，但**不是这个话头该接的**。
            //   话题锁只挡「主人的私事」，挡不住游戏话题；所以再加一道「他还在说话」：
            //   聊天没结束时，自动评论一律先压住（结算评价压着，等聊完再补）。
            if (!interactive && SwaetSituation.ShouldHoldAutoComment(scene.Type, out string situationWhy))
            {
                if (scene.Type == "finish" && heldScene == null)
                {
                    heldScene = scene;
                    heldAt = now;
                    heldForConversation = true;
                    SwaetLog.Log($"[场景] {situationWhy} → 结算评价先压着，等这一轮聊完再补");
                }
                else if (!conversationBlockedLogged)
                {
                    conversationBlockedLogged = true;
                    SwaetLog.Log($"[场景] {situationWhy} → 这次自动评论不说了（先接他的话）");
                }

                return;
            }

            conversationBlockedLogged = false;

            if (!force && !interactive && now - lastCommentTick < (long)(Math.Max(0, config.CommentCooldownSeconds) * 1000))
                return;

            if (Busy && !interactive)
                return;

            // 同一局结算的第二份快照（结算返回时被当成新一局的那种）不再评一遍。
            // 指纹不含连击：第二份的连击是过程值，包含它就挡不住了。
            string finishKey = !interactive ? SwaetFinishGuard.Key(scene) : "";
            if (finishKey.Length > 0
                && SwaetFinishGuard.ShouldSkip(finishKey, lastFinishKey, lastFinishAt, now))
            {
                SwaetLog.Log("[打图] 这局结算已经评过（收到重复快照）→ 这条不说了");
                return;
            }

            lastCommentTick = now;

            if (!interactive)
                commentsThisPlay++;

            var overlay = SwaetPlugin.Instance.PetOverlay;
            if (overlay == null)
                return;

            if (finishKey.Length > 0)
            {
                lastFinishKey = finishKey;
                lastFinishAt = now;
            }

            // ★ 2026-12-12 用户第 4 条：心情差到破罐破摔时，结算可以拒绝评价（难点触发：12% + 30 分钟冷却）
            if (!interactive && !force && scene.Type == "finish" && SwaetMood.TryRefuse(out string refuseWhy))
            {
                string refusal = SwaetMood.RefusalLine(config.Favor);

                SwaetLog.Log($"[心情] 这局拒绝评价（{refuseWhy}）：{refusal}");
                overlay.Say(refusal);
                SwaetPlugin.Instance.Memory?.AddSwaetScene(refusal);
                SwaetMind.NoteSpoke("finish");

                if (config.CommentVoice)
                    overlay.Tts?.Speak(refusal, "sad");

                return;
            }

            if (!client.IsConfigured)
            {
                // 没填 Key：第一次直接提醒去哪填，之后用本地台词垫场
                string line = !keyHintShown
                    ? "唔…你还没给我 API Key 呢。按 Ctrl+Shift+J 打开侧边栏，在「设置 → 智能」里填一下，我就能吐槽了。"
                    : Persona.FallbackLine(config.Favor, scene.Type, scene.Part);

                keyHintShown = true;
                overlay.Say(line);
                SwaetPlugin.Instance.Memory?.AddSwaetScene(line);

                if (config.CommentVoice)
                    overlay.Tts?.Speak(line);

                return;
            }

            Busy = true;

            pending?.Cancel();
            pending = new CancellationTokenSource();
            var token = pending.Token;

            var memory = SwaetPlugin.Instance.Memory;

            // ★ 2026-11-06：评论从事件触发到真正发请求之间可能已经过了几秒。
            //   先把快照刷新成**现在**的连击 / acc / miss；如果已经换图 / 离开 Player，
            //   这条旧评论就不说了（用户反馈：她拿过早的数据回答）。
            if (!interactive)
            {
                var liveWatcher = SwaetPlugin.Instance.Watcher;

                if (liveWatcher != null && !liveWatcher.RefreshScene(scene))
                {
                    SwaetLog.Log($"[时效] {scene.Type} 快照已经过期（换图 / 已离开打图）→ 这条不说了");
                    return;
                }
            }

            // ★ 用户 2026-10-24 第 2 条：打图评论不能总是「你的水平不该 / 稳住」。
            //   先给她一句**这次只从哪个角度说**（成绩 / 准度 / 段落密度 / 歌曲进度 / 日常…），
            //   再给这个角度用得上的材料；角度会轮换，避免连着说同一件事。
            if (!interactive)
            {
                scene.DailyNote = SwaetContext.DailyNote(memory);
                scene.Focus = SwaetCommentDirector.Build(scene);
            }

            // ★ 多轮对话：这次「正在发生什么」先记进历史（她下次能接着这一局聊），
            //   而 SnapshotForRequest() 会把末尾这条还没被回答的 user 去掉，
            //   避免和下面这次请求的 user 重复。
            string user = Persona.BuildScene(scene);

            // ★ 用户 2026-10-04 第 3 条：她经历的每件事也**实时改心情**
            //   （结算打好/打砸、miss、断连、残血、被摸头…）——心情又会写进下一次的 system。
            // ★ 2026-12-12 第 3 条：被摸要带**部位**（头/脸/腰/大腿…落在她身上是不同的事），
            //   否则「被摸」永远只有一种反应。
            SwaetMood.ApplyEvent(scene.Type, scene.Acc, scene.Miss, scene.FullCombo, scene.Part);
            SwaetEmotionState.ApplyEvent(scene.Type, scene.Acc, scene.Miss, scene.FullCombo);
            SwaetMood.Decay();

            // 把「这次到底给了她什么」打进日志（截断）——
            // 排查「她为什么说胡话」时，第一件事就是看她收到的原文；
            // 以前日志里只有「她说：…」，看不到输入，只能靠猜（这次就是靠它才定位到读图和榜单）。
            SwaetLog.Log($"[场景 {scene.Type}] 给她的原文（{user.Length} 字）：" +
                         (user.Length > 220 ? user[..220] + "…" : user));

            // ⚠️ **评论用更低温度**：温度高了她会把键型/画面的词拼在一起造新词。
            //    同一台机器、同一张 LN 图（yax03 - stresstest）实测：1.3 时 11 句里 4 句读不通；
            //    离线 A/B（0.9 / 1.3 各 8 句）里 0.9 那组不仅全通顺，还更具体（会说「Best 才 96.77%」）。
            //    聊天仍然用玩家自己设的 ChatTemperature —— 聊天有上下文、句子也短，风险小得多。
            double sceneTemperature = Math.Min(Math.Max(0.2, config.Temperature), read_comment_temperature_cap);

            if (config.Temperature > read_comment_temperature_cap && !temperatureCapLogged)
            {
                temperatureCapLogged = true;
                SwaetLog.Log($"评论温度按「读得懂优先」压到 {read_comment_temperature_cap:F1}" +
                             $"（设置里是 {config.Temperature:F2}；聊天不受影响）");
            }

            // system prompt 里只放人格 + 长期笔记 + 账号画像 +「最近说过的话」；对话历史走 messages 数组
            // ★ 2026-11-08：只有真正「在打图」的评论才喂打图短句；
            //   选歌 / 读图 / 摸头仍然用原来的按关系示例，别把「断连」那套贴到摸头上。
            bool gameplayComment = scene.Type is "start" or "finish" or "combo" or "break" or "miss"
                or "accdrop" or "lowhp" or "section" or "accrise" or "daily" or "pattern";

            // ★ 2026-11-21（用户：抚摸时反复提选图）：摸头 / 抚摸是交互，不是「看屏幕」——
            //   这个场景下不把“此刻画面 / 本局数据 / 活动记录”塞进 system，否则她会把「还在选图」当话头。
            bool interactiveScene = scene.Type is "pet" or "pet_refuse" or "headpat" or "headpat_refuse";

            string system = Persona.BuildSystem(config.Favor, config.ExtraPersona,
                                                 BuildMemoryBlock(memory, proactive: !interactive,
                                                                  includeActivity: !interactiveScene,
                                                                  noScreen: interactiveScene),
                                                 includeKeyTerms: scene.Type == "pattern",
                                                 commentMode: gameplayComment);

            // ★ 用户 2026-10-24 第 1/3 条：他刚要求「别骂我 / 别聊游戏」时，**打图评论也要遵守**；
            //   再把"你刚才说过什么、做过什么"带上，免得评论和她刚说的话撞车。
            string requestBlockForComment = SwaetRequest.BuildPromptBlock();

            if (requestBlockForComment.Length > 0)
                system += "\n\n" + requestBlockForComment;

            // ★ 2026-11-22：永久规矩对**打图评论**同样生效（尤其「不许说某个词」）。
            string rulesForComment = SwaetRules.BuildPromptBlock();

            if (rulesForComment.Length > 0)
                system += "\n\n" + rulesForComment;

            string behaviorForComment = SwaetBehavior.PromptBlock();

            if (behaviorForComment.Length > 0)
                system += "\n\n" + behaviorForComment;

            string continuityForComment = SwaetContinuity.BuildBlock(memory);

            if (continuityForComment.Length > 0)
                system += "\n\n" + continuityForComment;

            // 评论不需要 24 条完整历史；16 条足够接住这一局和最近聊天。
            var history = memory?.SnapshotForRequest(16) ?? new List<ChatMessage>();

            // ★ 2026-11-21（用户第 1 条：「打图时思考时间可稍微久一些，应景的情况下可以评价更全面」）：
            //   判断类（开局 / 段落 / 准度回升 / 结算）值得多想两秒，也允许输出长一点；
            //   事件类（断连 / miss / 掉准度 / 残血 / 日常）要快，仍然不开思考。
            //   以前一刀切 thinking:false + 120 token，结算是"看完了立刻说"，只能念成绩。
            bool judgementComment = scene.Type is "start" or "finish" or "section" or "accrise" or "pattern";

            // 评论本来就只要求几十个字：判断类给思考留额度（结算 600，其余 400），事件类 200。
            int commentMaxTokens = SwaetTokenBudget.Comment(scene.Type);
            bool commentThinking = judgementComment;

            Task.Run(async () =>
            {
                var reply = await client.AskAsync(system, history, user, token, sceneTemperature, imageDataUrl,
                                                  "打图评价", maxTokens: commentMaxTokens, thinking: commentThinking)
                    .ConfigureAwait(false);

                // ★ 2026-11-22（用户：「像和 QQ 里的 AI 聊天一样，别按表回话」）：
                //   她**可以**决定这次不说话。模型回 [安静] / 只有省略号，就是「这次没什么想说的」——
                //   这不是失败，绝不拿兜底台词顶上去（顶上去就又变成定式回答了）。
                if (reply != null && SwaetMind.IsSilence(reply.Text))
                {
                    SwaetLog.Log($"[念头] {scene.Type} 她选择不出声");
                    SwaetMind.NoteQuiet();
                    post(() => Busy = false);
                    return;
                }

                // ★ 他刚答应的要求（别凶他）被她这条评论违反了 → 提醒一次，让她重说。
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
                {
                    reply.Text = SwaetRequest.Soften(reply.Text);

                    // ★ 2026-11-21（用户：抚摸时反复提选图）：交互类场景先过一道「屏幕词」闸门。
                    //   他本人在聊选图时放行；否则她一提选图 / 界面 / 第几次，就让她只说这次触碰。
                    if (interactiveScene)
                    {
                        string? lastUserText = memory?.History.LastOrDefault(m => m.IsUser && !m.IsScene)?.Content;
                        string? screenTalk = SwaetPetGate.FindScreenTalk(reply.Text, lastUserText)
                                             ?? SwaetPetGate.FindCountTalk(reply.Text);

                        if (screenTalk != null)
                        {
                            SwaetLog.Log($"[抚摸] 又提了「{screenTalk}」→ 让她只说这次触碰");

                            var petRetry = await client.AskAsync(
                                    system + "\n\n" + SwaetPetGate.ReminderBlock(screenTalk),
                                    history, user, token, sceneTemperature, imageDataUrl,
                                    origin: "抚摸·别提选图", maxTokens: commentMaxTokens, thinking: false)
                                .ConfigureAwait(false);

                            if (petRetry != null && !string.IsNullOrWhiteSpace(petRetry.Text))
                                reply = petRetry;

                            reply.Text = SwaetRequest.Soften(reply.Text);

                            string? still = SwaetPetGate.FindScreenTalk(reply.Text, lastUserText)
                                            ?? SwaetPetGate.FindCountTalk(reply.Text);

                            if (still != null)
                            {
                                SwaetLog.Log($"[抚摸] 重说还是提了「{still}」→ 这条不说了");
                                post(() => Busy = false);
                                return;
                            }
                        }
                    }

                    // ★ 用户 2026-10-24 第 2 条：「评价过于单一（以你的水平 / 稳住）」。
                    //   提示词里写了几遍，模型还是会滑回万能句 → 这里**代码兜底换角度**；
                    //   重说一遍还犯，这条评论干脆不说（宁可不开口，也不再说同一句）。
                    string? boiler = SwaetCommentGate.FindBoilerplate(reply.Text);

                    if (boiler != null)
                    {
                        SwaetLog.Log($"[评论] 又用万能句「{boiler}」→ 换一个具体角度重说");

                        var angleRetry = await client.AskAsync(system + "\n\n" + SwaetCommentGate.AngleWarning(boiler),
                                                               history, user, token, sceneTemperature, imageDataUrl,
                                                               origin: "打图评价·换角度",
                                                               maxTokens: commentMaxTokens, thinking: commentThinking)
                            .ConfigureAwait(false);

                        if (angleRetry != null && !string.IsNullOrWhiteSpace(angleRetry.Text))
                            reply = angleRetry;

                        reply.Text = SwaetRequest.Soften(reply.Text);

                        if (SwaetCommentGate.FindBoilerplate(reply.Text) is { } still)
                        {
                            SwaetLog.Log($"[评论] 重说又用了「{still}」→ 这条不说了");
                            post(() => Busy = false);
                            return;
                        }
                    }

                    // ★ 2026-11-21（用户：检查旧优化有没有被顶掉）：
                    //   长期记忆里他早定过「打图时不许说你该收/能收」，
                    //   可 PlayerLevel 的提示词一直教她「可以自然地说这张你该收」，把禁令顶掉了。
                    //   11-21 13:00 真机就说了「这张你本来就该收」。提示词已改，这里再兜一道。
                    if (SwaetToneGate.FindForbidden(reply.Text) is { } bannedTone)
                    {
                        SwaetLog.Log($"[评论] 说了禁句「{bannedTone}」（该收/能收/收歌）→ 让她重说");

                        var toneRetry = await client.AskAsync(
                                system + "\n\n" + SwaetToneGate.ForbiddenWarning(bannedTone),
                                history, user, token, sceneTemperature, imageDataUrl,
                                origin: "打图评价·禁句重说", maxTokens: commentMaxTokens, thinking: commentThinking)
                            .ConfigureAwait(false);

                        if (toneRetry != null && !string.IsNullOrWhiteSpace(toneRetry.Text))
                            reply = toneRetry;

                        reply.Text = SwaetRequest.Soften(reply.Text);

                        if (SwaetToneGate.FindForbidden(reply.Text) is { } stillBanned)
                        {
                            SwaetLog.Log($"[评论] 重说又用了「{stillBanned}」→ 这条不说了");
                            post(() => Busy = false);
                            return;
                        }
                    }

                    // ★ 2026-11-21（用户第 3 条）：「前面连得挺顺的」「这段别急着跟节拍」
                    //   「手开始散了」「白攒了」—— 比喻 / 解说词，听着不像真人，像回放解说。
                    //   命中就让她**说事实**重说一次；重说还犯，这条评论不说。
                    if (SwaetToneGate.FindCliche(reply.Text) is { } cliche)
                    {
                        SwaetLog.Log($"[评论] 用了比喻 / 解说词「{cliche}」→ 让她说事实、重说");

                        var plainRetry = await client.AskAsync(
                                system + "\n\n" + SwaetToneGate.ClicheWarning(cliche),
                                history, user, token, sceneTemperature, imageDataUrl,
                                origin: "打图评价·说事实", maxTokens: commentMaxTokens, thinking: commentThinking)
                            .ConfigureAwait(false);

                        if (plainRetry != null && !string.IsNullOrWhiteSpace(plainRetry.Text))
                            reply = plainRetry;

                        reply.Text = SwaetRequest.Soften(reply.Text);

                        if (SwaetToneGate.FindCliche(reply.Text) is { } stillCliche)
                        {
                            SwaetLog.Log($"[评论] 重说又用了「{stillCliche}」→ 这条不说了");
                            post(() => Busy = false);
                            return;
                        }
                    }

                    // ★ 2026-12-13（用户：「说话别那么多解释」）：冒出「也就是说 / 指的是 /
                    //   相当于 / 原因是」这种科普句 → 让她直接说判断，重说还犯这条就不说。
                    if (SwaetToneGate.FindExplanation(reply.Text) is { } explanation)
                    {
                        SwaetLog.Log($"[评论] 她在解释「{explanation}」→ 让她直接说判断");

                        var explainRetry = await client.AskAsync(
                                system + "\n\n" + SwaetToneGate.ExplanationWarning(explanation),
                                history, user, token, sceneTemperature, imageDataUrl,
                                origin: "打图评价·别解释", maxTokens: commentMaxTokens, thinking: commentThinking)
                            .ConfigureAwait(false);

                        if (explainRetry != null && !string.IsNullOrWhiteSpace(explainRetry.Text))
                            reply = explainRetry;

                        reply.Text = SwaetRequest.Soften(reply.Text);

                        if (SwaetToneGate.FindExplanation(reply.Text) is { } stillExplain)
                        {
                            SwaetLog.Log($"[评论] 重说还在解释「{stillExplain}」→ 这条不说了");
                            post(() => Busy = false);
                            return;
                        }
                    }

                    // ★ 2026-11-21（用户：「打图的评价没必要把信息都完整复制念出来」）：
                    //   一句里报了 acc / 连 / miss / FC 两类以上 → 让她只挑一个在意的点说。
                    int metricKinds = SwaetToneGate.CountMetrics(reply.Text);

                    if (metricKinds >= 2)
                    {
                        SwaetLog.Log($"[评论] 一句里念了 {metricKinds} 类成绩数据 → 让她挑一个说");

                        var reciteRetry = await client.AskAsync(
                                system + "\n\n" + SwaetToneGate.ReciteWarning(),
                                history, user, token, sceneTemperature, imageDataUrl,
                                origin: "打图评价·别念成绩", maxTokens: commentMaxTokens, thinking: commentThinking)
                            .ConfigureAwait(false);

                        if (reciteRetry != null && !string.IsNullOrWhiteSpace(reciteRetry.Text))
                            reply = reciteRetry;

                        reply.Text = SwaetRequest.Soften(reply.Text);
                    }

                    // ★ 用户 2026-10-24（上下文）：她已经问过两遍「饭吃了没」、他也没接 ——
                    //   这一条评论就**别说了**。真人不会每两分钟催同一件事；
                    //   以前评论这条路没有"别念叨"的检查，所以她能在聊天和评论里连催四遍（真机日志实锤）。
                    string? repeated = SwaetContext.RepeatIssue(reply.Text, memory);

                    if (repeated != null)
                    {
                        SwaetLog.Log($"[上下文] 这次不说了：{repeated}");

                        post(() => Busy = false);
                        return;
                    }

                    string? violated = SwaetRequest.Violation(reply.Text) ?? SwaetRules.Violation(reply.Text);

                    if (violated != null)
                    {
                        SwaetLog.Log($"[任务] 评论没做到他要求的事：{violated}");

                        var again = await client.AskAsync(system + "\n\n" + SwaetRequest.ReminderBlock(violated),
                                                          history, user, token, sceneTemperature, imageDataUrl,
                                                          origin: "打图评价·人味重说",
                                                          maxTokens: commentMaxTokens, thinking: commentThinking)
                            .ConfigureAwait(false);

                        if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                            reply = again;
                    }

                    // 重说过的那句也要过一遍「答应过的事」（去括号 / 换掉骂人词）
                    reply.Text = SwaetRequest.Soften(reply.Text);

                    // 他说过「别老是压力我」，重说一遍**还在点评他打得怎么样** → 这条评论就别说了。
                    string? pressureAgain = SwaetRequest.PressureViolation(reply.Text);

                    if (pressureAgain != null)
                    {
                        SwaetLog.Log($"[上下文] 这次不说了（他刚说过别给他压力）：{pressureAgain}");

                        post(() => Busy = false);
                        return;
                    }
                }

                // ★ 数字闸门：她不许说出「她能看到的文本」里没有的数字
                //   （实测会编「20984 经验 / 31609」这种；提示词拦不住，代码拦）。
                // ★ scene 传进去是为了「她的评价和眼前这一局对不上」那条闸门（用户 2026-10-03 图二）。
                reply = await enforceNumberGate(client, system, history, user, token, sceneTemperature, imageDataUrl, reply,
                                                null, null, null, null, null, scene, origin: "打图评价",
                                                maxTokens: commentMaxTokens, thinking: commentThinking)
                    .ConfigureAwait(false);

                // 评论也可能把内部数据表照抄出来：宁可这条不说，也不念表。
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text)
                    && SwaetLeakGate.Find(reply.Text) is { } commentLeak)
                {
                    SwaetLog.Log($"[评论] 回复里带了内部数据（{commentLeak}）→ 这条不说了");
                    reply = null;
                }

                post(() =>
                {
                    Busy = false;

                    // ★ 2026-11-06：接口回来时再核对一次。超过 15 秒 / 已经换图 / 已经离开
                    //   这一局，就不再拿旧快照说出口 —— 宁可这条不说，也不报过时的数字。
                    if (!interactive && SwaetPlugin.Instance.Watcher?.SceneStillCurrent(scene) == false)
                    {
                        SwaetLog.Log($"[时效] {scene.Type} 回复回来时数据已过期（超过 15 秒或已换图）→ 这条不说了");
                        return;
                    }

                    if (reply == null || string.IsNullOrWhiteSpace(reply.Text))
                    {
                        string fallback = Persona.FallbackLine(config.Favor, scene.Type, scene.Part);
                        string? fallbackEmotion = !string.IsNullOrEmpty(scene.Emotion)
                            ? scene.Emotion
                            : SwaetPetting.FindByName(scene.Part)?.Emotion;

                        if (!string.IsNullOrEmpty(fallbackEmotion))
                            overlay.ShowEmotion(fallbackEmotion, 1.8, delayMs: 0);

                        // ⚠️ 只有真的说出来了才念语音（她不在画面上时 Say 会返回 false）
                        if (overlay.Say(fallback) && config.CommentVoice)
                            overlay.Tts?.Speak(fallback, fallbackEmotion);

                        // 生成/说出的兜底台词也要登记进短期记忆（用户要求每句都记录）
                        memory?.AddSwaetScene(fallback);

                        return;
                    }

                    reply.Text = SwaetSpeech.Naturalize(reply.Text);

                    if (SwaetVoiceGate.Find(reply.Text) is { } commentVoice)
                    {
                        reply.Text = SwaetVoiceGate.Clean(reply.Text);
                        SwaetLog.Log($"[说话] 评论去掉自我解释 / 助手腔（{commentVoice}）");
                    }

                    reply.Text = SwaetBehavior.ApplyToReply(reply.Text);

                    // 2026-11-07 实验：出口评审 —— 先清理，再决定这句话值不值得进记忆。
                    var commentReview = SwaetCritic.Review(reply.Text);

                    if (commentReview.Changed)
                        reply.Text = commentReview.Text;

                    // ★ 2026-12-05：先把这一句的情绪定下来，再让 TTS 合成 ——
                    //   原来是先 Speak、后 showEmotionFor，声音永远慢一张脸（抚摸时干脆拿到 null）。
                    string? voiceEmotion = showEmotionFor(reply, overlay, scene);

                    bool spoken = overlay.Say(reply.Text);

                    if (spoken)
                        SwaetMind.NoteSpoke(scene.Type);

                    if (spoken && config.CommentVoice)
                        overlay.Tts?.Speak(reply.Text, voiceEmotion);

                    SwaetLog.Log($"她说：{reply.Text}");

                    // 她的打图评论也标成「打图事件」：超出上限时优先被丢弃，不会挤掉真实聊天
                    if (commentReview.MemoryWorthy)
                        memory?.AddSwaetScene(reply.Text);
                    else
                        SwaetLog.Log($"[评审] 这条评论不进记忆：{commentReview.Issue}");

                    if (!string.IsNullOrEmpty(reply.Remember))
                        memory?.Remember(reply.Remember!);

                    applyFavor(reply.FavorDelta);

                    SwaetPlugin.Instance.SaveConfigQuietly();
                });
            }, token);
        }

        /// <summary>
        /// 拼给 system prompt 的记忆块：长期笔记 + 账号画像 + **她最近说过的话**。
        /// 「最近说过的话」是防复读的关键 —— 模型看不到自己刚说过什么时，
        /// 就会反复用同一个句式（实测：连着几句都是「你这笨蛋」）。
        /// </summary>
        public static string BuildMemoryBlock(SwaetMemory? memory, string? currentText = null, bool includeActivity = true,
                                               bool proactive = false, bool noScreen = false)
        {
            if (memory == null)
                return "";

            // ★ 2026-10-24：长期记忆**只留一份**。
            //   下面的 ①（ImportantBlock）已经逐条列过，NotesBlock 再列一遍就是同样的二十行写两遍
            //   （实测：重复 20 行 / 1229 字，占整个 system 的 14%）。
            // ★ 2026-11-07：账号画像**单独一块**，不能跟笔记一起被预算丢掉（真机就是这里丢的）。
            string profile = memory.ProfileBlock();
            string notes = memory.NotesBlock(includeLongTerm: false, includeProfile: false);

            // ★ 2026-10-24 第 2 条（用户）：「让当前聊天的话题回复权重大一些，避免出现说不应景的话」。
            //   做法：把最近几轮**真聊天**逐字摆到记忆块的**最前面**（当前话题 > 长期记忆 > 旧重话），
            //   并且从 ② 里剔掉这几条（同一句话不该在 system 里出现两次，也不该被当成"旧事"）。
            //   打图评价也走这里 —— 于是他在聊自己的事时，评论不会再冒出「连击稳一点」。
            var topicMessages = memory.CurrentTopicMessages();
            string currentTopic = memory.CurrentTopicBlock();

            // ★ 2026-10-24（用户：「她的上下文能力还是不够强，加强上下文结合能力」）：
            //   在"最近四句原话"之外，再补一份**推导出来的账本** —— 她问了他什么还没答、
            //   他亲口说过什么状态、他纠正过她什么、同一个话题她已经念叨了几遍、
            //   以及"刚才 / 那个 / 第二个"该对上哪张图。全部来自记忆推导，不花接口。
            string context = SwaetContext.Build(memory, currentText);

            // ★ 2026-10-24（用户第 1 条「加滚动摘要」）：更早的对话压成一段叙事，
            //   排在"此刻"之后、长期记忆之前 —— 先接眼前，再想更早。
            string summary = SwaetSummary.Block(memory);

            // ★ 2026-11-20（用户：「上周和她聊的话题无法被记得了」）：
            //   摘要 / 长期记忆都不存「哪天聊过什么」，所以补一层按天话题日记。
            //   他明着问以前（记得吗 / 之前 / 上周 / 上次）→ 列 8 天、必进 system；
            //   平时只当两天的背景，可丢。
            bool recallQuestion = SwaetTopicDiary.LooksLikeRecallQuestion(currentText);
            string diary = SwaetTopicDiary.BuildBlock(memory, currentText, recallQuestion);

            string important = memory.ImportantBlock(count: 6, skip: topicMessages,
                                                     maxLongTerm: 10, query: currentText);
            string recent = memory.RecentLinesBlock(4);

            // ★ 用户 2026-10-03：「问她一些她刚说的话其中的内容，她马上不记得 / 说其他话题了」——
            //   她念过数据的旧回答会被剔出 messages（见 SwaetMemory.IsDataDump），
            //   所以这里把「她刚才说过的话」逐字补进 system（明确标注那是她说过的话、不是本局数据）。
            string recall = memory.RecallBlock(3);

            // ★ 2026-11-06：打图时只把**本局**的活动记录带进来。
            //   上一局的「218 连 / miss 0」留在历史里，模型会把它当现在 → 用户看到的
            //   「回答的是过早的数据」。本局开始前的场景一律不进这一段。
            var watcher = SwaetPlugin.Instance?.Watcher;
            long playStarted = watcher?.InGameplay == true ? watcher.PlayStartedAtMs : 0;
            string activity = includeActivity ? memory.ActivityBlock(sinceMs: playStarted) : "";

            // ★ 用户 2026-10-03：「她的每一句回答都要**基于记忆的权重**来回答」——
            //   把"最该先依据的事"按权重排好放进来（长期记忆 + 权重最高的那几句主人的话）。
            //   （上面已经算好并带上了近因加成 / 剔除了当前话题，这里不再重复计算）

            // ★ 用户 2026-10-04：
            //   第 1 条「对话要完全依照**有时效性的记忆和搜索内容**回答」→ 加「你只知道这些」（含时间标注规矩）；
            //   第 3 条「心情变量实时变化、影响她说的话」→ 把当前心情的话风指引放进来。
            string grounding = SwaetMemory.GroundingBlock();
            string mood = SwaetMood.Describe();
            string moodScale = SwaetMood.EvaluationScaleBlock();

            if (moodScale.Length > 0)
                mood = mood.Length > 0 ? mood + "\n" + moodScale : moodScale;
            string emotionNow = SwaetEmotionState.Describe();

            // ★ 用户 2026-10-24：「让她能实时获取和玩家看见听见一样的信息并为它所用」——
            //   把**此刻**（界面 / 这一局打到第几秒 / 音乐在不在放 / 刚才听到的判定音）拼进 system。
            //   排在「当前话题」之后、「长期记忆」之前：**先接话**，再接眼前的画面/声音，最后才是旧事。
            //   没采样 / 设置里关掉 / 数据过期 → 空串（不拿旧数据当此刻）。
            string senses = noScreen ? "" : SwaetSenses.Describe();

            // ★ 2026-11-21（用户：抚摸时反复提选图）：交互类场景（摸头 / 抚摸）**不把屏幕状态**塞进去。
            //   以前她每次都看到「画面：你现在在选歌界面，已经待了 2:17」，于是十句抚摸十句在说选图。
            string liveStats = includeActivity && !noScreen ? watcher?.DescribeLiveForPrompt() ?? "" : "";

            // ★ 2026-11-07 实验：不再无脑全拼。每个块带优先级 / 是否可丢，
            //   由 SwaetContextAssembler 在固定预算内挑；顺序仍然是“先接眼前，再想旧事”。
            var parts = new List<SwaetContextAssembler.Part>();

            void add(string name, string text, int priority, bool optional)
            {
                if (string.IsNullOrWhiteSpace(text))
                    return;

                parts.Add(new SwaetContextAssembler.Part
                {
                    Name = name,
                    Text = text,
                    Priority = priority,
                    Optional = optional,
                });
            }

            // ★ 2026-11-07：新增「此刻场景」—— 玩家在干什么、你们是不是还在聊。
            //   它只用来决定“现在该不该开口 / 该先接哪句”，不会被念出来。
            //   排在当前话题之后、旧记忆之前：先接眼前，再想以前。
            add("当前话题", currentTopic, 100, false);
            // ★ 2026-11-22：她此刻的精力 / 手上在干嘛 / 念头 / 想不想开口。
            //   这块就是她「在场」的证据 —— 丢了就又变成只会接话的播报机。
            add("她此刻", SwaetMind.BuildWakeBlock(SwaetPlugin.Instance?.Config?.Favor ?? -1), 99, false);
            add("此刻场景", noScreen ? "" : SwaetSituation.DescribeForPrompt(proactive, memory), 96, false);
            add("对话账本", context, 98, false);
            add("实时感官", senses, 95, false);
            add("本局实时数据", liveStats, 94, false);
            // ★ 2026-11-20：他问「以前」时，日记比「重要旧话」更该先留（那里只有他以前的 6 句，
            //   而且不含她自己说过的话题）。平时只占两行、可丢。
            add("话题日记", diary, recallQuestion ? 97 : 74, !recallQuestion);
            // ★ 2026-11-20：摘要从「可选、优先级 65」改成**必带**。
            //   真机一天日志里被预算丢了 81 次 —— 长期记忆等于没有。
            add("滚动摘要", summary, 89, false);
            add("重要旧话", important, 90, true);
            add("活动记录", activity, 70, true);
            // 心情 / 情绪是她“有性格”的一部分，不能一超预算就先丢 —— 丢了就变成客服腔。
            add("心情", mood, 93, false);
            add("情绪", emotionNow, 92, false);
            // ★ 2026-12-12 第 3 条：她得知道自己面板上都有什么 —— 版本 / 在线胶囊 / 记录 / 设置 /
            //   播放器 / 分区，他问起时不能只会说「不知道」。面板还没挂上时这块是空串，不会编。
            //   只在真聊天里带（打图评论不需要，也别让评论突然提面板）。
            if (!string.IsNullOrWhiteSpace(currentText))
                add("你的面板", SwaetPanelFacts.BuildPromptBlock(currentText), 91, false);
            add("只依据这些", grounding, 85, false);
            // 账号数据很小、但被问到的概率不低；**不可丢**，且优先级高于所有旧事。
            add("主人账号", profile, 99, false);
            add("账号/笔记", notes, 55, true);
            // ★ 2026-11-21（用户：聊天弱）：这两块以前是低优先级可选，预算一紧先被丢，
            //   她就接不上自己上一句、也不知道自己最近怎么开头 —— 闲聊最关键的两块反而最先没。
            add("她刚才说过的话", recall, 88, false);
            add("最近开头", recent, 87, false);

            // ★ 用户 2026-10-23 第 1 条：直播弹幕会被定期写进短期记忆（kind=scene）。
            //   必须让她知道「那是直播间观众说的，不是主人说的」，否则她会答错对象。
            if (memory.HasLiveComments())
            {
                add("直播间提示",
                    "【直播间】以「〔直播间观众〕」开头的记录是**直播间观众**说的话（主人在直播），不是主人说的。"
                    + "可以自然接一嘴（尤其有人喊你、聊到你、或者在说你坏话时），但没人提到你就别主动报弹幕，也不许逐条复述。",
                    80, true);
            }

            // ★ 用户反复强调：「每句对话和行为都要进短期记忆，每次生成都要根据记忆生成」。
            //   记忆块已经把他的旧话、她刚说过的话、最近活动都放进来了；这里再写死一条硬规则，
            //   防止模型无视记忆另起炉灶。
            parts.Add(new SwaetContextAssembler.Part
            {
                Name = "记忆使用规矩",
                Priority = 86,
                Optional = false,
                Text = "【每次开口前，先对一遍记忆】先看【你们此刻正在聊的话题】【你最近的活动记录】"
                       + "【你刚才说过的话】；至少接住其中一件正在发生的事，再决定说什么。"
                       + "**不许**装作没发生过、**不许**把旧事当新事、也**不许**完全无视记忆另起一个无关话题。",
            });

            // ★ 2026-11-20：预算 2600 → 3000。摘要现在必带（最多 600 字），
            //   话题日记在「问以前」时也要整块进来；2600 会把它们重新挤掉。
            // ★ 2026-11-21（用户：聊天弱）：3000 → 3600。把「她刚才说过的话 / 最近开头 / 记忆规矩」
            //   抬成必带之后，3000 已经装不下摘要 + 当前话题 + 感官了。
            string assembled = SwaetContextAssembler.Assemble(parts, 3600, out var dropped);

            if (dropped.Count > 0)
            {
                SwaetLog.Log("[上下文] 预算不够，这次没带：" + string.Join("、", dropped)
                             + $"（原 {parts.Sum(p => p.Text.Length)} 字 → {assembled.Length} 字）");
            }

            return assembled;
        }

        /// <summary>
        /// 决定这次要切什么表情 —— **标记优先，没标记就按她说的话兜底**。
        ///
        /// 移植自 oc.py：它的 <c>on_sentence_started</c> 就是
        /// <c>self._ai_emotion_hint or detect_emotion_from_text(text)</c>，
        /// 所以桌面版的她表情换得很勤。模型经常忘记打 [[emotion:]] 标记，
        /// 只靠标记的话大部分时候都不会有表情。
        /// </summary>
        private static string? showEmotionFor(SwaetReply reply, PetOverlay overlay, SwaetScene? scene = null)
        {
            string? emotion = reply.Emotion;
            string source = "标记";

            if (string.IsNullOrEmpty(emotion))
            {
                // ★ 用户 2026-10-24 第 3 条：**当前主导情绪**先按权重挑一个表情。
                //   生气时更容易 angry、害羞时更容易 shy；也可能挑到"站立"（返回 null），
                //   那就继续往下走关键词 / 好感度 / 心情兜底。
                if (SwaetEmotionState.Intensity >= 0.5)
                {
                    emotion = SwaetEmotionState.Pick();

                    if (!string.IsNullOrEmpty(emotion))
                        source = $"从当前情绪（{SwaetEmotionState.Kind}）按权重挑的";
                }
            }

            if (string.IsNullOrEmpty(emotion))
            {
                emotion = SwaetEmotion.DetectFromText(reply.Text);
                source = "从话里看出来的";
            }

            if (string.IsNullOrEmpty(emotion) && scene != null && !string.IsNullOrEmpty(scene.Emotion))
            {
                // ★ 2026-12-05：抚摸场景自带 shy / angry。模型回来时视觉表情早已过期，
                //   这句话的语音不能再靠「猜」——场景给的情绪优先于心情兜底。
                emotion = scene.Emotion;
                source = "场景带的情绪";
            }

            if (string.IsNullOrEmpty(emotion))
            {
                // 下一道：她给出的好感度增减其实就代表心情，而且每次都有
                // （关系近的时候"被夸"= 害羞，不是大笑 —— 见 SwaetEmotion.FromFavorDelta）
                emotion = SwaetEmotion.FromFavorDelta(reply.FavorDelta, SwaetPlugin.Instance.Config?.Favor ?? 0);
                source = $"从好感度 {reply.FavorDelta:+#;-#;0} 看出来的";
            }

            if (string.IsNullOrEmpty(emotion))
            {
                // ★ 用户 2026-10-04 第 3 条：「心情会影响她说的话**和表情**」——
                //   前三道都没结论时，用**心情变量**兜一个表情（担心→sad、害羞→shy、开心→laugh…）。
                emotion = SwaetMood.EmotionHint();
                source = $"从心情看出来的（{SwaetMood.LogLine()}）";
            }

            if (string.IsNullOrEmpty(emotion))
                return null;

            double seconds = SwaetEmotionState.Kind.Length > 0
                ? SwaetEmotionState.ExpressionSeconds
                : SwaetEmotion.DurationMs / 1000;

            SwaetLog.Log($"表情：{emotion}（{source}，停留 {seconds:F1} 秒）");
            overlay.ShowEmotion(emotion, seconds);
            return emotion;
        }

        /// <summary>好感度变动（带上设置里的成长倍率）。</summary>
        private void applyFavor(int delta)
        {
            if (delta == 0)
                return;

            int applied = (int)Math.Round(delta * Math.Max(0, config.FavorMultiplier));

            if (applied == 0)
                return;

            int before = config.Favor;
            config.Favor = Math.Clamp(config.Favor + applied, 0, 1000);
            SwaetLog.Log($"好感度 {config.Favor}（{applied:+#;-#;0}）");

            // ★ 2026-11-22：她自己的状态里也记着「关系到哪一步了」
            SwaetMind.SetFavor(config.Favor);

            // ★ 升档了就说一句（oc.py 的 add_favor 就是这么做的）：
            //   「按好感度说不同的话」里最直观的一环 —— 关系变了要让她自己说出来，
            //   而不是等主人去看设置里的数字（用户明确说过：别把好感度数字报给他）。
            string oldTier = Persona.TierOf(before);
            string newTier = Persona.TierOf(config.Favor);

            if (oldTier == newTier || SwaetLines.TierUp(newTier) is not { } line)
                return;

            SwaetLog.Log($"关系进入「{Persona.TierName(config.Favor)}」阶段（{oldTier} → {newTier}）：{line}");
            SwaetPlugin.Instance.Memory?.AddSwaetScene(line);
            SwaetPlugin.PostDelayed(() => SwaetPlugin.Instance.PetOverlay?.Say(line), 800);
        }

        // ==================== 指令：安静一会儿 / 可以说话了 ====================

        private bool quietBlockedLogged;

        /// <summary>现在是不是在「安静」期（她自己不主动开口）。</summary>
        public bool IsQuiet => config.QuietUntilUnix > DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>安静还剩几分钟（向上取整；没在安静就是 0）。</summary>
        public int QuietMinutesLeft
        {
            get
            {
                long left = config.QuietUntilUnix - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                return left <= 0 ? 0 : (int)Math.Ceiling(left / 60.0);
            }
        }

        /// <summary>
        /// 这次该不该开口。
        /// 交互类（主人来搭话、摸她头）永远该开口；她自己主动的评论在「安静期」里要闭嘴。
        /// （抽成纯函数是为了单测 —— 真机上要验证这句得先点开对话框，成本高。）
        /// </summary>
        public bool ShouldSpeak(bool interactive) => interactive || !IsQuiet;

        /// <summary>
        /// 让她安静一会儿（秒）。安静期间**她自己不主动开口**（打图/选歌/读图/日常全停），
        /// 但主人来找她说话、摸她头照旧有反应 —— 主人主动的互动不该被这个指令吞掉。
        /// </summary>
        public void QuietFor(double seconds)
        {
            seconds = Math.Clamp(seconds, 10, 24 * 3600);
            config.QuietUntilUnix = DateTimeOffset.UtcNow.AddSeconds(seconds).ToUnixTimeSeconds();
            quietBlockedLogged = false;

            string how = seconds >= 3600 ? $"{seconds / 3600:F1} 小时" : $"{seconds / 60:F0} 分钟";
            SwaetLog.Log($"[指令] 安静 {how}（到 {DateTime.Now.AddSeconds(seconds):HH:mm} 为止；这期间她自己不说话，你找她她还会答）");

            SwaetPlugin.Instance?.SaveConfigQuietly();
        }

        /// <summary>解除安静。</summary>
        public void ResumeTalking()
        {
            config.QuietUntilUnix = 0;
            quietBlockedLogged = false;
            SwaetLog.Log("[指令] 解除安静，她又开始主动说话了");
            SwaetPlugin.Instance?.SaveConfigQuietly();
        }

        private static readonly string[] resume_words =
        {
            "可以说话", "可以说了", "说话吧", "别安静", "不用安静", "继续说话", "解除安静", "叫我说话", "可以出声", "理理我"
        };

        private static readonly string[] quiet_words =
        {
            "别说话", "不要说话", "别说啦", "闭嘴", "别吵", "少说两句", "先别说了", "先别说话", "别出声",
            "安静点", "安静一点", "安静一下", "安静会儿", "安静一会"
        };

        /// <summary>聊天味的词：带这些就别当指令（「怎么这么安静」「是不是很吵」）。</summary>
        private static readonly string[] chatty_words =
        {
            "怎么", "为什么", "是不是", "这么", "那么", "好像", "有点", "觉得"
        };

        /// <summary>指令类型。</summary>
        public enum CommandKind
        {
            None,
            Quiet,
            Resume,
        }

        /// <summary>
        /// 「安静」出现在聊天里的概率太高（「你今天好安静」「怎么这么安静」），
        /// 所以它**必须带祈使后缀**才算指令：安静点 / 安静一下 / 安静会儿 / 安静 10 分钟。
        /// </summary>
        private static bool isQuietRequest(string t)
        {
            foreach (string w in quiet_words)
            {
                if (t.Contains(w, StringComparison.Ordinal))
                    return true;
            }

            return Regex.IsMatch(t, @"安静(点|一点|一下|会儿|一会|几|[\d一二三四五六七八九十])");
        }

        /// <summary>
        /// 把主人的一句话解析成指令（**纯函数，方便单测**；执行在 <see cref="tryCommand"/>）。
        ///
        /// ⚠️ 三个防误判的门槛（实测很必要）：
        ///   1. 句子要短（≤ 16 字）——「你今天怎么这么安静」是聊天，不是指令；
        ///   2. **先判「解除」再判「安静」**（「别安静了」里也含「安静」两个字）；
        ///   3. 「安静」必须带祈使后缀，整句还不许出现疑问词。
        /// </summary>
        public static (CommandKind Kind, double Seconds) ParseCommand(string text, bool currentlyQuiet)
        {
            string t = (text ?? "").Trim();

            if (t.Length == 0 || t.Length > 16)
                return (CommandKind.None, 0);

            // ★ 2026-11-22：他打字会带空格（「安静 10 分钟」），以前 isQuietRequest 要求「安静」后面
            //   紧跟后缀，带空格就整条失效。判断前先把空白去掉。
            string compact = Regex.Replace(t, @"\s+", "");

            // ★ 「打图的时候别说话 / 打歌别出声」不是叫她整个人闭嘴（那会连聊天都不回），
            //   而是只停打图评论 —— 交给 SwaetRequest 那条路（NoGameTalk）。
            if (SwaetRequest.HitsGameTalkMute(t))
                return (CommandKind.None, 0);

            // ★ 「先别说这个了」是换话题，不是叫她闭嘴 —— 否则她当场安静十分钟，后面那句"聊点别的"根本没机会说。
            if (SwaetRequest.IsTopicDismissal(t))
                return (CommandKind.None, 0);

            foreach (string w in resume_words)
            {
                if (compact.Contains(w, StringComparison.Ordinal))
                    return currentlyQuiet ? (CommandKind.Resume, 0) : (CommandKind.None, 0);
            }

            foreach (string w in chatty_words)
            {
                if (compact.Contains(w, StringComparison.Ordinal))
                    return (CommandKind.None, 0);      // 「怎么这么安静」是聊天
            }

            return isQuietRequest(compact) ? (CommandKind.Quiet, parseQuietSeconds(compact)) : (CommandKind.None, 0);
        }

        /// <summary>
        /// 「安静 10 分钟 / 别说话了 / 可以说话了」这类**指令**的本地解析：
        /// 命中就立刻执行 + 立刻回一句，**不走接口**（保证说到做到，也不花钱）。
        /// </summary>
        private bool tryCommand(string text, PetOverlay overlay)
        {
            var (kind, seconds) = ParseCommand(text, IsQuiet || config.QuietUntilUnix != 0);

            switch (kind)
            {
                case CommandKind.Resume:
                    ResumeTalking();
                    replyToCommand(overlay, SwaetLines.ResumeConfirm(config.Favor));
                    return true;

                case CommandKind.Quiet:
                {
                    // ★ 用户 2026-10-24 第 1 条：「别说话」也要**看她当时的心情**答不答应 ——
                    //   以前这条指令永远是"立刻闭嘴"，等于有求必应。
                    //   她正在气头上时可以先顶一句（这次就不进安静，让模型回她的话）。
                    var request = new PlayerRequest
                    {
                        Kind = RequestKind.BeQuiet,
                        Raw = text,
                        Seconds = seconds,
                        Urgency = SwaetRequest.urgencyOf(text),
                    };

                    var how = SwaetRequest.DecideNow(request, config.Favor, SwaetPlugin.Instance.Watcher?.InGameplay == true);

                    SwaetRequest.Handle(request, how, SwaetPlugin.Instance.Watcher?.InGameplay == true);

                    if (how == Compliance.Refuse)
                    {
                        // 这次不答应：**保留** turnNote（等一下让模型回她那句顶嘴）
                        SwaetLog.Log("[任务] 「别说话」她这次不答应 → 让模型回（可以顶一句）");
                        return false;
                    }

                    // 这条走的是本地台词，不经过模型 —— 别把"刚答应的事"留到下一轮 prompt 里。
                    SwaetRequest.ConsumeTurnNote();

                    QuietFor(seconds);
                    replyToCommand(overlay, SwaetLines.QuietConfirm(config.Favor));
                    return true;
                }

                default:
                    return false;
            }
        }

        /// <summary>
        /// 数字闸门（见 <see cref="SwaetNumberGate"/>）：
        /// 回答里出现「她能看到的文本」里没有的数字 → 带着提醒**重生成一次**；
        /// 还是编 → 返回 null（调用方会走不含数字的兜底台词）。
        ///
        /// 允许集合只从 <paramref name="system"/> + <paramref name="user"/> 里取 ——
        /// 也就是**她这次真正看到的东西**（含打图上下文、难度行、记忆块、主人原话）。
        /// </summary>
        private async Task<SwaetReply?> enforceNumberGate(DeepSeekClient client, string system, List<ChatMessage> history,
                                                         string user, CancellationToken token, double temperature,
                                                         string? imageDataUrl, SwaetReply? reply,
                                                         string? rawUserText = null, string? currentMapName = null,
                                                         MapDifficultyReport? report = null,
                                                         List<string>? staleNames = null,
                                                         List<MapLibrary.Candidate>? candidates = null,
                                                         SwaetScene? scene = null, bool searched = false,
                                                         string origin = "", int? maxTokens = null, bool? thinking = null)
        {
            try
            {
                var cand = candidates ?? new List<MapLibrary.Candidate>();
                string gateSystem = SwaetMemory.StripActivityBlock(system);

                // 允许集合 = 她这次看到的全部文本（system + 主人说过的话 + 主人这句）。
                // ⚠️ 只收 **user 侧**的历史，不收她自己的旧回答：
                //    她上一轮的编造（「7.9057」那种）如果算进允许集合，就会被一直"合法复述"下去 ✗；
                //    而真实数据本来就在 system/上下文里 ✓，不需要靠她的旧话来背书。
                //
                // ⚠️ **打图场景记录（kind=scene）也要排除**（真机实锤 2026-10-03 图二）：
                //    成绩单上是「准度 98.01% / 最大连击 2995 / miss 5」，
                //    她却说「miss 0 是干净，可 218 连……准度该往 98 以上压」—— 218 是**以前某一局**的连击。
                //    场景记录是 user 消息，以前全被算进"允许数字"，等于旧数据永远合法 ✗。
                //    他的**聊天**话（chat）仍然算允许（他说过的数字可以复述），场景记录不算。
                var sources = new List<string?> { gateSystem, user };

                foreach (var m in history)
                {
                    if (string.Equals(m.Role, "assistant", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (m.IsScene)
                        continue;

                    sources.Add(m.Content);
                }

                var allowed = SwaetNumberGate.CollectAllowed(sources.ToArray());
                var bad = SwaetNumberGate.FindSuspicious(reply?.Text, allowed);

                // ★ 术语闸门（见 <see cref="SwaetPatternGate"/>）：数字有人管了，键型词以前没人管 ——
                //   数据里没有 jumptrill 时她完全可能说「这图全是 jumptrill」（用户强调不许胡编）。
                string allowedText = string.Join("\n", sources.FindAll(s => !string.IsNullOrEmpty(s)));
                var foreign = SwaetPatternGate.FindForeign(reply?.Text, allowedText);

                // ★ 「她搬了**别的图的名字**过来」（真机实锤：`Murumo's Hard` 换了三张图还在复述）——
                //   数字/档位/键型都有闸门了，**图名**以前没人管，而它恰恰是最容易被复述的。
                var staleUsed = SwaetStaleNameGate.FindStale(reply?.Text, staleNames ?? new List<string>());

                // ★ 档位名闸门（见 <see cref="SwaetTierGate"/>）：数字、键型词都有人管了，
                //   **档位名（Reform 10 mid/high / < LN 5 mid / Epsilon）以前没人管** ——
                //   真机实锤：她编了一条「Epsilon mid/high」，之后每问一次难度都原样复述（换图也不改口）。
                var foreignTier = SwaetTierGate.FindForeign(reply?.Text, allowedText);

                // ★ 「他没问数据，她却念了一串数据」（用户 2026-10-02：
                //   「随便评价几句『这图挺难的』她也会跳出 rework 的数据」）。
                //   只对**聊天**判（评论那条路的 user 是场景说明，不是主人原话）。
                // ★ 2026-11-20：问「alpha / technic / 键型」这类图内硬数据时，不算「随口评价」。
                bool asksMapFacts = !string.IsNullOrEmpty(rawUserText)
                                     && SwaetRemarkGate.AsksAboutMapFacts(rawUserText);

                bool unsolicited = !asksMapFacts && !string.IsNullOrEmpty(rawUserText)
                                   && SwaetRemarkGate.IsBareRemark(rawUserText)
                                   && SwaetRemarkGate.DumpsData(reply?.Text);

                // ★ 「他**在问数据**，她却一个数据都没给」（反问 / 打岔 / 只回一句「挺难的」）。
                //   真机实锤（2026-10-03）：问「这张什么难度」，她答「等下，你要我说哪张？」——
                //   数据就在上下文里，用户的要求也是「问难度如实报、不许含糊」。
                bool missed = !string.IsNullOrEmpty(rawUserText)
                              && SwaetRemarkGate.AsksForDifficulty(rawUserText)
                              && !SwaetRemarkGate.AsksAboutSegments(rawUserText)
                              && !SwaetRemarkGate.AsksPatternOnly(rawUserText)
                              && !SwaetRemarkGate.RecitesData(reply?.Text);

                // ★ 「他问的是**能不能打**，她却无脑念了一遍 rework 数据」（用户 2026-10-03 截图）。
                //   判断题要的是判断 + 建议，不是五项报告 —— 念了 ≥3 项就算答非所问。
                bool judgement = !string.IsNullOrEmpty(rawUserText) && SwaetRemarkGate.AsksJudgement(rawUserText);

                bool dumpedOnJudgement = judgement && report != null
                                         && MapDifficulty.MissingItems(reply?.Text, report).Count <= 2;

                // ★ 「他问的是难度/段位，她漏项了」——用户为漏项投诉过两次
                //   （「没有说出 ln 的难度和具体的键型」），所以五项一个都不许漏。
                var missingItems = (!string.IsNullOrEmpty(rawUserText)
                                    && SwaetRemarkGate.AsksForFullReport(rawUserText)
                                    && !judgement)
                    ? MapDifficulty.MissingItems(reply?.Text, report)
                    : new List<string>();

                // ★ 「他**没问难度数据**，她却贴了整份报告」（用户 2026-10-03 第二次反馈：
                //   「问她『这图能不能打』『这图能不能行』时太容易直接贴脸 rework 数据了导致答非所问」）。
                bool dataAsked = !string.IsNullOrEmpty(rawUserText)
                                 && (SwaetRemarkGate.AsksForFullReport(rawUserText)
                                     || SwaetRemarkGate.AsksForDifficulty(rawUserText)
                                     || SwaetRemarkGate.AsksAboutSegments(rawUserText)
                                     || asksMapFacts
                                     || MapDifficulty.AsksAboutPattern(rawUserText, report));

                bool reportDumped = !dataAsked && !judgement && report != null
                                    && MapDifficulty.MissingItems(reply?.Text, report).Count <= 2;

                // ★ 「他问这段什么键型，她却把 rework 数据念了一遍」（用户 2026-12-13 实锤）——
                //   键型问句要的是「这段是 X，难在哪」，不是段星 / NPS / 百分比。
                bool patternDumped = !string.IsNullOrEmpty(rawUserText)
                                     && SwaetRemarkGate.AsksPatternOnly(rawUserText)
                                     && SwaetRemarkGate.DumpsNumbers(reply?.Text);

                // ★ 「他让你推荐一张图，你却没说候选里的任何一张」（用户 2026-10-03：
                //   「我让她给我推荐一张图打时，她直接按照当前选的谱难度来推荐了，不像真人的回复」）。
                bool recommendMissed = cand.Count > 0
                                       && !MapLibrary.MentionsAny(reply?.Text, cand);

                // ★ 「他问多少星，她却报了 rework 报告」（离线实测 2026-10-03）——
                //   官方星数和 rework 难度是**两套刻度**（踩坑 91），问星数就该报星数。
                bool starMissed = report != null && report.OfficialStar > 0
                                  && SwaetRemarkGate.AsksForStar(rawUserText)
                                  && !SwaetNumberGate.ContainsNear(reply?.Text, report.OfficialStar);

                // ★ 「他问某个具体键型，她却用『百分之十出头』糊过去」——用户要求过「确切数据要答得出来」。
                bool patternMissing = !string.IsNullOrEmpty(rawUserText)
                                      && MapDifficulty.AsksAboutPattern(rawUserText, report)
                                      && !SwaetRemarkGate.RecitesData(reply?.Text);

                // ★ 「他问难度，可这张图我这边真没算出数据，她却不吭声（或去翻旧数据）」——
                //   用户 2026-10-03：「她会评价上一张识别到的图，而不是**回答不知道**」。
                bool noDataMissed = report == null
                                    && !string.IsNullOrEmpty(rawUserText)
                                    && SwaetRemarkGate.AsksForDifficulty(rawUserText)
                                    && !SwaetRemarkGate.SaysNoData(reply?.Text);

                // ★ 「他问的是游戏里的事，她却突然来一句感情/撒娇」（用户 2026-10-03：
                //   「和她讨论图的难度时她时不时蹦出一句『才没有更喜欢你』」）——见 SwaetOffTopicGate。
                bool gameQuestion = SwaetRemarkGate.AsksAboutGame(rawUserText);

                var offTopic = gameQuestion
                    ? SwaetOffTopicGate.FindRelationshipNoise(reply?.Text)
                    : new List<string>();

                // ★ 「她的评价和眼前这一局对不上」（用户 2026-10-03 图二：成绩单 98.01% / 2995 连 / miss 5，
                //   她说「miss 0 是干净，可 218 连…」）——见 SwaetCommentGate。
                var contradict = scene != null
                    ? SwaetCommentGate.FindContradictions(reply?.Text, scene.Acc, scene.Miss,
                                                          (int)Math.Round(scene.Combo), scene.FullCombo, scene.OnResults)
                    : new List<string>();

                // ★ 「这些算法，包括之前的算法（话题锁等）不能出现在她的对话中」（用户 2026-10-04）——
                //   见 SwaetMetaGate：她嘴里不许出现话题锁/权重/门槛/算法/参数/记忆块/系统提示… 这些词。
                var meta = SwaetMetaGate.FindMeta(reply?.Text);

                // ★ 用户 2026-10-04：她**假装查过**（「我查了一下 / 网上说」）但这一轮其实没联网 →
                //   让她重说（和数字/机制那几道闸门同一族）。
                bool fakeSearch = !searched && SwaetWeb.ClaimsSearch(reply?.Text);

                if (bad.Count == 0 && foreign.Count == 0 && foreignTier.Count == 0 && staleUsed.Count == 0
                    && offTopic.Count == 0 && contradict.Count == 0 && meta.Count == 0 && !fakeSearch
                    && !unsolicited && !missed && !dumpedOnJudgement && missingItems.Count == 0
                    && !patternMissing && !noDataMissed && !reportDumped && !recommendMissed && !starMissed
                    && !patternDumped)
                    return reply;

                if (bad.Count > 0)
                    SwaetLog.Log($"[闸门] 她说了数据里没有的数字：{string.Join("、", bad)} → 让她重说一次");

                if (foreign.Count > 0)
                    SwaetLog.Log($"[闸门] 她说了数据里没有的键型：{string.Join("、", foreign)} → 让她重说一次");

                if (foreignTier.Count > 0)
                    SwaetLog.Log($"[闸门] 她念了数据里没有的档位名：{string.Join("、", foreignTier)}"
                                 + "（多半是拿历史里别的图的数据答的）→ 让她重说一次");

                if (staleUsed.Count > 0)
                    SwaetLog.Log($"[闸门] 她搬了别的图的名字：{string.Join("、", staleUsed)}"
                                 + "（这次没给过她这些词）→ 让她重说一次");

                if (offTopic.Count > 0)
                    SwaetLog.Log($"[闸门] 主人在问正事（「{rawUserText}」），她却冒了一句无关的感情台词："
                                 + $"{string.Join("、", offTopic)} → 让她重说一次");

                if (unsolicited)
                    SwaetLog.Log(judgement
                        ? $"[闸门] 主人在问「能不能打」（「{rawUserText}」），她却念了一串难度数据 → 让她重说一次"
                        : $"[闸门] 主人只是随口评价（「{rawUserText}」），她却念了难度数据 → 让她重说一次");

                if (dumpedOnJudgement)
                    SwaetLog.Log($"[闸门] 主人在问「能不能打」，她把五项报告念了一遍"
                                 + $"（只漏 {MapDifficulty.MissingItems(reply?.Text, report).Count} 项）→ 让她给判断");

                if (missed)
                    SwaetLog.Log($"[闸门] 主人在问数据（「{rawUserText}」），她一个数据都没给"
                                 + "（反问/打岔也算）→ 让她照着上下文再答一次");

                if (missingItems.Count > 0)
                    SwaetLog.Log($"[闸门] 主人在问难度，她漏了这几项：{string.Join("、", missingItems)} → 让她补全");

                if (patternMissing)
                    SwaetLog.Log($"[闸门] 主人在问某个具体键型（「{rawUserText}」），她没给数 → 让她照明细报");

                if (noDataMissed)
                    SwaetLog.Log($"[闸门] 主人在问难度，可这张图没算出数据，她没如实说 → 让她说「不知道」");

                if (reportDumped)
                    SwaetLog.Log($"[闸门] 主人没问难度数据（「{rawUserText}」），她却贴了整份 rework 报告 → 让她先答问题");

                if (patternDumped)
                    SwaetLog.Log($"[闸门] 主人问的是键型（「{rawUserText}」），她却念了 rework / 段星 / 百分比 → 让她只说这一段");

                if (recommendMissed)
                    SwaetLog.Log($"[闸门] 主人让她推荐一张图，她没点名候选里的任何一张 → 让她从候选里挑");

                if (starMissed)
                    SwaetLog.Log($"[闸门] 主人在问「多少星」，她没报官方星数（{report!.OfficialStar:F2}）→ 让她报星数");

                if (contradict.Count > 0)
                    SwaetLog.Log($"[闸门] 她的评价和这一局对不上：{string.Join("；", contradict)} → 让她照真实成绩重说");

                if (meta.Count > 0)
                    SwaetLog.Log($"[闸门] 她把**自己的机制**说出来了：{string.Join("、", meta)}"
                                 + "（话题锁/权重/门槛/算法这些一个字都不许出现在她嘴里）→ 让她重说一次");

                if (fakeSearch)
                    SwaetLog.Log("[闸门] 她说「我查了 / 网上说」，可这一轮**并没有联网**（没有检索结果）→ 让她重说一次");

                string warning = (bad.Count > 0 ? SwaetNumberGate.BuildWarning(bad) : "")
                                 + (foreign.Count > 0 ? SwaetPatternGate.BuildWarning(foreign) : "")
                                 + (foreignTier.Count > 0 ? SwaetTierGate.BuildWarning(foreignTier, currentMapName) : "")
                                 + (staleUsed.Count > 0 ? SwaetStaleNameGate.BuildWarning(staleUsed, currentMapName) : "")
                                 + (offTopic.Count > 0 ? SwaetOffTopicGate.BuildWarning(offTopic, currentMapName) : "")
                                 + (unsolicited
                                     ? (judgement ? SwaetRemarkGate.BuildJudgementWarning(currentMapName)
                                                  : SwaetRemarkGate.BuildWarning())
                                     : "")
                                 + (dumpedOnJudgement ? SwaetRemarkGate.BuildJudgementWarning(currentMapName) : "")
                                 + (missed ? SwaetRemarkGate.BuildAnswerWarning(currentMapName) : "")
                                 + (missingItems.Count > 0 ? SwaetRemarkGate.BuildMissingWarning(missingItems) : "")
                                 + (patternMissing ? "\n\n（⚠️ 主人问的是**某个具体键型占多少** —— "
                                     + "照上面给你的**键型明细**把那一项连**百分比**一起报出来（数字照抄），"
                                     + "**不许**用「挺多的 / 百分之十出头」这种不给数的说法。）" : "")
                                 + (noDataMissed ? SwaetRemarkGate.BuildNoDataWarning(currentMapName) : "")
                                 + (reportDumped ? SwaetRemarkGate.BuildFocusWarning(rawUserText) : "")
                                 + (patternDumped ? SwaetRemarkGate.BuildPatternOnlyWarning() : "")
                                 + (recommendMissed ? MapLibrary.BuildMissedWarning(cand) : "")
                                 + (starMissed
                                     ? $"\n\n（⚠️ 主人问的是**多少星** —— 报**官方星数 {report!.OfficialStar:F2} 星**"
                                       + "（就是他图上那行的数）；rework 难度是**另一套刻度**，问星数时别拿它顶。"
                                       + "1~2 句、不超过 80 字。）"
                                     : "")
                                 + (meta.Count > 0 ? SwaetMetaGate.BuildWarning(meta) : "")
                                 + (fakeSearch ? SwaetWeb.BuildClaimWarning() : "")
                                 + (contradict.Count > 0 && scene != null
                                     ? SwaetCommentGate.BuildWarning(contradict, scene.Acc, scene.Miss,
                                                                     (int)Math.Round(scene.Combo))
                                     : "");

                var retry = await client.AskAsync(system, history, user + warning,
                                                 token, temperature, imageDataUrl,
                                                 origin.Length > 0 ? origin + "·重说" : "",
                                                 maxTokens: maxTokens, thinking: thinking).ConfigureAwait(false);

                var badAgain = SwaetNumberGate.FindSuspicious(retry?.Text, allowed);
                var foreignAgain = SwaetPatternGate.FindForeign(retry?.Text, allowedText);
                var foreignTierAgain = SwaetTierGate.FindForeign(retry?.Text, allowedText);
                var staleAgain = SwaetStaleNameGate.FindStale(retry?.Text, staleNames ?? new List<string>());
                var offTopicAgain = gameQuestion
                    ? SwaetOffTopicGate.FindRelationshipNoise(retry?.Text)
                    : new List<string>();
                bool unsolicitedAgain = !string.IsNullOrEmpty(rawUserText)
                                        && SwaetRemarkGate.IsBareRemark(rawUserText)
                                        && SwaetRemarkGate.DumpsData(retry?.Text);
                bool missedAgain = !string.IsNullOrEmpty(rawUserText)
                                   && SwaetRemarkGate.AsksForDifficulty(rawUserText)
                                   && !SwaetRemarkGate.AsksAboutSegments(rawUserText)
                                   && !SwaetRemarkGate.AsksPatternOnly(rawUserText)
                                   && !SwaetRemarkGate.RecitesData(retry?.Text);
                bool dumpedOnJudgementAgain = judgement && report != null
                                              && MapDifficulty.MissingItems(retry?.Text, report).Count <= 2;
                var missingAgain = (!string.IsNullOrEmpty(rawUserText)
                                    && SwaetRemarkGate.AsksForFullReport(rawUserText)
                                    && !judgement)
                    ? MapDifficulty.MissingItems(retry?.Text, report)
                    : new List<string>();
                bool patternMissingAgain = !string.IsNullOrEmpty(rawUserText)
                                           && MapDifficulty.AsksAboutPattern(rawUserText, report)
                                           && !SwaetRemarkGate.RecitesData(retry?.Text);
                bool noDataMissedAgain = report == null
                                         && !string.IsNullOrEmpty(rawUserText)
                                         && SwaetRemarkGate.AsksForDifficulty(rawUserText)
                                         && !SwaetRemarkGate.SaysNoData(retry?.Text);

                bool dataAskedAgain = !string.IsNullOrEmpty(rawUserText)
                                      && (SwaetRemarkGate.AsksForFullReport(rawUserText)
                                          || SwaetRemarkGate.AsksForDifficulty(rawUserText)
                                          || SwaetRemarkGate.AsksAboutSegments(rawUserText)
                                          || asksMapFacts
                                          || MapDifficulty.AsksAboutPattern(rawUserText, report));

                bool reportDumpedAgain = !dataAskedAgain && !judgement && report != null
                                         && MapDifficulty.MissingItems(retry?.Text, report).Count <= 2;

                bool patternDumpedAgain = !string.IsNullOrEmpty(rawUserText)
                                          && SwaetRemarkGate.AsksPatternOnly(rawUserText)
                                          && SwaetRemarkGate.DumpsNumbers(retry?.Text);

                bool recommendMissedAgain = cand.Count > 0
                                            && !MapLibrary.MentionsAny(retry?.Text, cand);

                bool starMissedAgain = report != null && report.OfficialStar > 0
                                       && SwaetRemarkGate.AsksForStar(rawUserText)
                                       && !SwaetNumberGate.ContainsNear(retry?.Text, report.OfficialStar);

                var contradictAgain = scene != null
                    ? SwaetCommentGate.FindContradictions(retry?.Text, scene.Acc, scene.Miss,
                                                          (int)Math.Round(scene.Combo), scene.FullCombo, scene.OnResults)
                    : new List<string>();

                var metaAgain = SwaetMetaGate.FindMeta(retry?.Text);
                bool fakeSearchAgain = !searched && SwaetWeb.ClaimsSearch(retry?.Text);

                if (retry != null && !string.IsNullOrWhiteSpace(retry.Text)
                    && badAgain.Count == 0 && foreignAgain.Count == 0 && foreignTierAgain.Count == 0
                    && staleAgain.Count == 0 && metaAgain.Count == 0 && !fakeSearchAgain
                    && offTopicAgain.Count == 0
                    && contradictAgain.Count == 0
                    && !unsolicitedAgain && !missedAgain && !dumpedOnJudgementAgain && missingAgain.Count == 0
                    && !patternMissingAgain && !noDataMissedAgain && !reportDumpedAgain && !recommendMissedAgain
                    && !starMissedAgain && !patternDumpedAgain)
                    return retry;

                SwaetLog.Log($"[闸门] 重说还是编（数字 {string.Join("、", badAgain)}"
                             + $" / 键型 {string.Join("、", foreignAgain)}"
                             + $" / 档位 {string.Join("、", foreignTierAgain)}"
                             + $" / 旧图名 {string.Join("、", staleAgain)}"
                             + (metaAgain.Count > 0 ? " / 又说了机制 " + string.Join("、", metaAgain) : "")
                             + $" / 无关台词 {string.Join("、", offTopicAgain)}"
                             + (contradictAgain.Count > 0 ? " / 和这局对不上 " + string.Join("；", contradictAgain) : "")
                             + (unsolicitedAgain ? " / 又念了数据" : "")
                             + (dumpedOnJudgementAgain ? " / 问能不能打还是念报告" : "")
                             + (reportDumpedAgain ? " / 没问数据还是贴报告" : "")
                              + (patternDumpedAgain ? " / 问键型还是念数字" : "")
                             + (recommendMissedAgain ? " / 还是没点名候选" : "")
                             + (starMissedAgain ? " / 还是没报星数" : "")
                             + (missedAgain ? " / 又没给数据" : "")
                             + (patternMissingAgain ? " / 键型还是没给数" : "")
                             + (noDataMissedAgain ? " / 还是没说不知道" : "")
                             + (missingAgain.Count > 0 ? " / 还漏着 " + string.Join("、", missingAgain) : "") + "）"
                             + "→ 这次改用不含数据的兜底台词（他在问数据/问能不能打的话，由代码如实答）");
                return null;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "数字闸门出错（这次不拦了）");
                return reply;
            }
        }

        /// <summary>
        /// 指令的回应：说一句 + 写进记忆（不走接口，保证「说到做到」）。</summary>
        private static void replyToCommand(PetOverlay overlay, string line)
        {
            try
            {
                if (overlay.Say(line) && SwaetPlugin.Instance.Config?.ChatVoice == true)
                    overlay.Tts?.Speak(line);

                SwaetPlugin.Instance.Memory?.AddSwaet(line);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "指令回应失败（已忽略）");
            }
        }

        // ==================== 长期记忆：把一批短期对话压缩进去 ====================

        /// <summary>压缩任务是否在跑（别同时压两批）。</summary>
        private bool compressing;

        /// <summary>
        /// 压缩失败后的退避：真机 2026-10-24 15:33 一分钟连发 8 次、全天 52 次，
        /// 都是「模型没给出可用要点 → 下一帧又满足条件 → 再发」。失败必须越等越久。
        /// </summary>
        private readonly SwaetBackoff compressionBackoff = new();

        /// <summary>
        /// 短期记忆攒够了就把**权重最低的那批**压缩成长期记忆（用户 2026-10-03 第 5 条）。
        ///
        /// 用同一条接口链路（配置的模型），**温度压到 0.3**（这是整理事实，不是聊天）。
        /// 失败就算了（下次攒够再试）——绝不影响正常说话。
        /// </summary>
        public void MaybeCompressMemory()
        {
            try
            {
                var memory = SwaetPlugin.Instance.Memory;

                if (memory == null || compressing || !memory.NeedsCompression || !client.IsConfigured)
                    return;

                // 后台不烧 token：回到前台再压（数据还在，不会丢）。
                if (SwaetPresence.AutoPaused)
                    return;

                long now = Environment.TickCount64;

                if (!compressionBackoff.Ready(now))
                    return;

                var batch = memory.PickCompressionBatch();

                if (batch.Count == 0)
                {
                    compressionBackoff.Fail(now);
                    return;
                }

                compressing = true;

                const string system = "你是记忆整理器：把一段对话压缩成长期记忆要点，只留稳定事实、偏好、目标、关系变化。"
                                      + "输出 1~3 行，每行以「- 」开头，不要编号、不要解释。";

                string user = SwaetMemory.BuildCompressionUser(batch, memory.LongTerm);

                SwaetLog.Log($"[记忆] 短期记忆攒到 {memory.History.Count} 条 → 压缩 {batch.Count} 条进长期记忆…");

                Task.Run(async () =>
                {
                    bool applied = false;

                    try
                    {
                        var reply = await client.AskAsync(system, new List<ChatMessage>(), user, CancellationToken.None, 0.3,
                                                          origin: "压缩记忆")
                                              .ConfigureAwait(false);
                        var lines = SwaetMemory.ParseLongTerm(reply?.Text);

                        if (lines.Count == 0)
                        {
                            SwaetLog.Warn("[记忆] 压缩这一批没得到可用要点（这批先留着）");
                            return;
                        }

                        memory.ApplyCompression(batch, lines);
                        applied = true;
                        SwaetLog.Log($"[记忆] 已压进长期记忆（{lines.Count} 条）：{string.Join(" / ", lines)}");
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[记忆] 压缩失败（下次再说）");
                    }
                    finally
                    {
                        compressing = false;
                        long done = Environment.TickCount64;

                        if (applied)
                        {
                            compressionBackoff.Success(done);
                        }
                        else
                        {
                            long wait = compressionBackoff.Fail(done);
                            SwaetLog.Log($"[记忆] 压缩这次没成功 → {wait / 1000.0:F0} 秒内不再试"
                                         + $"（连续失败 {compressionBackoff.Failures} 次）");
                        }
                    }
                });
            }
            catch (Exception e)
            {
                compressing = false;
                long wait = compressionBackoff.Fail(Environment.TickCount64);
                SwaetLog.Warn(e, $"[记忆] 触发压缩失败（已忽略；{wait / 1000.0:F0} 秒内不再试）");
            }
        }

        // ==================== 滚动摘要：更早的对话压成一段 ====================

        /// <summary>摘要请求是否在跑（别叠着发）。</summary>
        private bool summarizing;

        /// <summary>上次尝试时间（失败后别每条消息都重试）。</summary>
        private long lastSummaryTry;

        /// <summary>
        /// 每帧都会调（见 <see cref="SwaetIdle"/>）；只有攒够旧聊天才真的发一次小请求。
        /// 和长期记忆压缩的区别：这里保留原话的最近 12 条，只摘要"更早的"，
        /// 失败也不影响聊天（下次再说）。
        /// </summary>
        public void MaybeUpdateRollingSummary()
        {
            try
            {
                var memory = SwaetPlugin.Instance.Memory;

                if (memory == null || summarizing || !client.IsConfigured)
                    return;

                // 后台不烧 token：回到前台再摘要（旧聊天还在，不会丢）。
                if (SwaetPresence.AutoPaused)
                    return;

                if (Environment.TickCount64 - lastSummaryTry < 30_000)
                    return;

                if (!SwaetSummary.ShouldUpdate(memory))
                    return;

                var batch = SwaetSummary.PickBatch(memory);

                if (batch.Count == 0)
                    return;

                summarizing = true;
                lastSummaryTry = Environment.TickCount64;

                string user = SwaetSummary.BuildUser(memory, batch);

                SwaetLog.Log($"[摘要] 把 {batch.Count} 条更早的聊天并进滚动摘要…");

                Task.Run(async () =>
                {
                    try
                    {
                        var reply = await client.AskAsync(SwaetSummary.SystemPrompt, new List<ChatMessage>(), user,
                                                          CancellationToken.None, 0.3, origin: "滚动摘要")
                                                  .ConfigureAwait(false);

                        int len = SwaetSummary.Apply(memory, reply?.Text, batch);

                        if (len == 0)
                            SwaetLog.Warn("[摘要] 这次没拿到可用摘要（旧摘要保留，下次再试）");
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[摘要] 更新失败（下次再说）");
                    }
                    finally
                    {
                        summarizing = false;
                    }
                });
            }
            catch (Exception e)
            {
                summarizing = false;
                SwaetLog.Warn(e, "[摘要] 触发失败（已忽略）");
            }
        }

        /// <summary>从「安静 10 分钟」「五分钟」「半小时」里读时长（默认 10 分钟）。</summary>
        private static double parseQuietSeconds(string t) => SwaetRequest.quietSeconds(t);

        /// <summary>
        /// 「这首歌 / 这张图」可以指代的对象：优先当前播放器里的曲目，其次当前谱面。
        /// 只用于把指代词补全成查询词，不会写进她的回答。
        /// </summary>
        private static string? CurrentSearchSubject()
        {
            try
            {
                var player = SwaetPlugin.Instance.Sidebar?.MusicPlayer;

                if (player != null
                    && !string.IsNullOrWhiteSpace(player.CurrentTitle)
                    && player.CurrentTitle != "还没有播放")
                {
                    string artist = player.CurrentArtist;

                    if (artist == "点 CD 展开曲库")
                        artist = "";

                    string music = (artist + " " + player.CurrentTitle).Trim();

                    if (music.Length > 1)
                        return music;
                }

                string? map = SwaetPlugin.Instance.Watcher?.CurrentMapName;

                if (string.IsNullOrWhiteSpace(map))
                    map = SwaetPlugin.Instance.Idle?.CurrentMapName;

                if (!string.IsNullOrWhiteSpace(map))
                {
                    // 谱面名末尾的 [难度名] 不是歌的一部分，带着它搜会搜成谱面页。
                    return Regex.Replace(map, @"\s*\[[^\]]*\]\s*$", "").Trim();
                }
            }
            catch
            {
                // 纯辅助信息，拿不到就不补全，绝不因为它影响聊天。
            }

            return null;
        }

        /// <summary>主人主动跟她说话（聊天窗口用）。</summary>
        /// <summary>
        /// 主人主动跟她说话（聊天窗口用）。
        ///
        /// <paramref name="dryRun"/> = **自测**：走完整条链路（上下文 / 闸门 / 重说 / 代码兜底），
        /// 但**不出声、不弹气泡、不写记忆**，只把结果写进日志（见 <see cref="SwaetConfig.DebugAskAtStartup"/>）。
        /// </summary>
        /// <param name="searchBlock">
        /// 这一次要带上的**联网检索结果**（见 <see cref="SwaetWeb"/>）。由"他明说搜一下"那条路
        /// 在后台搜完之后重跑一次 <see cref="Chat"/> 时传进来；非空表示"这一趟就是带结果来的"。
        /// </param>
        public void Chat(string text, bool dryRun = false, string? searchBlock = null, ChatMessage? quote = null)
        {
            if (string.IsNullOrWhiteSpace(text) || !config.Enabled)
                return;

            // 自测 / dry-run 也是真请求，后台时跳过；主人真正发来的聊天不受这条影响。
            if (dryRun && SwaetPresence.AutoPaused
                && Environment.GetEnvironmentVariable("SWAET_DEBUG_FORCE") != "1")
            {
                SwaetLog.Log("[后台] 自动问句（dry-run）跳过：osu! 不在前台，不花 token");
                return;
            }

            var overlay = SwaetPlugin.Instance.PetOverlay;
            if (overlay == null && !dryRun)
                return;

            if (dryRun)
            {
                // ★ 自测钩子（见 SwaetConfig.DebugAsk*）：把这句话走完整条聊天链路，
                //   但**不弹气泡、不念语音、不写记忆** —— 结果只进日志，方便开发者核对。
                SwaetLog.Log($"[自检] 自动问句（dry-run，不会出声也不会写记忆）：{text}");
            }

            var memory = SwaetPlugin.Instance.Memory;

            // 追搜用：这句话之前，你们最后一句真聊天（不拿打图场景记录当上下文）
            string? lastUser = memory?.History.LastOrDefault(m => m.IsUser && !m.IsScene)?.Content;
            string? lastAssistant = memory?.History.LastOrDefault(m => !m.IsUser && !m.IsScene)?.Content;

            if (!dryRun)
            {
                SwaetLog.Log($"主人对她说：{text}");

                // 搜索拿到结果后会**重跑一次 Chat**（searchBlock != null）：
                // 原话在第一次已经记过，重跑不能再记一遍，否则同一句话出现两次。
                if (searchBlock == null)
                    memory?.AddPlayer(text);
            }

            // ★ 2026-11-07：游戏内直接改她的长期行为。
            //   这类不需要 API Key，也不能等模型：先落盘，再当场回一句。
            if (!dryRun && SwaetBehavior.TryHandle(text, out string behaviorReply))
            {
                SwaetLog.Log($"[行为] 她答：{behaviorReply}");

                post(() =>
                {
                    bool said = overlay!.Say(behaviorReply);

                    if (said && config.ChatVoice)
                        overlay.Tts?.Speak(behaviorReply);

                    memory?.AddSwaet(behaviorReply);
                });

                return;
            }

            // ★ 2026-11-07：上一句的反馈（不错 / 不像人话 / 太长）。
            //   好例子立刻进运行时示例库；坏例子落成待补测试的清单。
            if (!dryRun && SwaetFeedback.TryHandle(text, memory, out string feedbackReply))
            {
                SwaetLog.Log($"[反馈] 她答：{feedbackReply}");

                post(() =>
                {
                    bool said = overlay!.Say(feedbackReply);

                    if (said && config.ChatVoice)
                        overlay.Tts?.Speak(feedbackReply);

                    memory?.AddSwaet(feedbackReply);
                });

                return;
            }

            // ★ 2026-11-22（用户：「用户可以通过言语规范她……且可以永久持续，她可以自行决定是否遵守」）：
            //   先认**永久规矩**。带「以后 / 每次 / 记住」的句子如果在这里命中，就不要再走
            //   「安静 10 分钟」那条短时指令 —— 否则「以后别说话」只会安静 12 小时，重启就忘。
            //   命中后**不立刻回固定句**：note 会进这一轮的提示词，让她用自己的话答应/拒绝。
            string ruleLog = "";
            bool ruleHandled = !dryRun && SwaetRules.TryHandle(text, config, out ruleLog);

            if (ruleHandled)
                SwaetLog.Log("[规矩] " + ruleLog);

            // ★ 先看是不是**指令**（安静 / 开始说话）—— 这类要立刻执行，不能等接口、也不能靠模型自觉。
            //   命中就当场回一句，并且记进记忆，这样「她答应过安静」这件事后面还查得到。
            //   （自测不问指令。）
            if (!dryRun && !ruleHandled && tryCommand(text, overlay!))
                return;

            if (!client.IsConfigured)
            {
                SwaetLog.Warn("[自检] 接口没配 API Key，自动问句无法验证");
                return;
            }

            pending?.Cancel();
            pending = new CancellationTokenSource();
            long generation = ++chatGeneration;
            var token = pending.Token;

            // ★ 2026-11-14：搜索改成**她自己的工具循环**（见 SwaetAgent）。
            //   这里不再提前替她搜、也不再抢跑：先让她自己决定查不查；
            //   `fallbackQuery` 只是"她第一轮完全没查"时的兜底（他明说 / 明显的外部事实），
            //   而且仍然由她组织答案，不塞 canned 回答。
            // ★ 2026-11-14：「这首歌 / 这张图」要能换成**当前真的在放 / 选中的**名字，
            //   否则搜出去的就是「这首歌出自哪里」这种代词。
            string? searchSubject = CurrentSearchSubject();
            string? userSearchQuery = SwaetWeb.QueryFromUserText(text, searchSubject);

            if (!string.IsNullOrWhiteSpace(searchSubject))
                SwaetLog.Log($"[搜索] 本轮可指代的对象：{searchSubject}");

            // ★ 2026-10-25 真机：他说「那你帮我搜一下」时原句没带关键词，旧逻辑干脆不搜，
            //   或者把「一下」当查询词（返回语文教材）。这里用上一轮真聊天补全。
            if (userSearchQuery == null && config.WebSearchEnabled && !dryRun
                && SwaetWeb.IsFollowUpSearch(text))
            {
                string? follow = SwaetWeb.BuildFollowUpQuery(text, lastUser, lastAssistant);

                if (!string.IsNullOrWhiteSpace(follow))
                {
                    userSearchQuery = follow;
                    SwaetLog.Log($"[搜索] 追问没带关键词 → 用上一轮上下文补全「{follow}」");
                }
            }

            bool anaphoraTalk = SwaetWeb.LooksLikeAnaphoraQuestion(text)
                                && SwaetWeb.QueryFromUserText(text, searchSubject) == null;

            bool asksLocalMapStyle = SwaetWeb.LooksLikeLocalMapStyleRequest(text);
            bool accusedOfLying = SwaetWeb.LooksLikeDeceptionAccusation(text);

            bool mapTalkNow = SwaetRemarkGate.AsksAboutSegments(text)
                              || SwaetRemarkGate.AsksAboutGame(text)
                              || anaphoraTalk
                              || asksLocalMapStyle;

            string? fallbackQuery = searchBlock == null ? userSearchQuery : null;

            if (fallbackQuery == null && searchBlock == null && config.WebSearchEnabled
                && config.WebSearchAuto && !dryRun && !mapTalkNow)
            {
                var (need, q, why) = SwaetWeb.AutoQuery(text, searchSubject);

                if (need)
                {
                    // 短追问（「哪个明星」）要接上一轮，不是拿「明星」两个字去搜
                    fallbackQuery = SwaetWeb.ContextualizeQuery(text, q, lastUser, lastAssistant);
                    SwaetLog.Log($"[搜索] 兜底判断：这句需要外面的事实（命中「{why}」）→ 她没自己查就用「{fallbackQuery}」");
                }
                else if (SwaetWeb.NeedsWeb(text, searchSubject))
                {
                    string forced = SwaetWeb.BuildQuery(text, searchSubject, text);

                    if (forced.Length >= 2)
                    {
                        fallbackQuery = forced;
                        SwaetLog.Log($"[搜索] 兜底判断：外部问句（标记表没命中）→ 她没自己查就用「{forced}」");
                    }
                }
            }

            // ★ 用户 2026-10-03 要求「全程监测我在游戏里的操作」：把**主人的原话**写进日志。
            //   以前日志里只有她说了什么 —— 于是"她说忘了刚才说过的话 / 答非所问"这类问题
            //   事后根本对不出来（不知道他到底问了什么）。
            SwaetLog.Log($"[聊天] 主人说：{(text.Length > 200 ? text.Substring(0, 200) + "…" : text)}");

            // ★ 用户 2026-10-04 第 3 条：心情变量**实时变化**（先按半衰期回落，再吃这句话的信号）。
            //   它会影响她接下来那句话的语气，以及没有表情标记/关键词时的表情兜底。
            SwaetMood.Decay();
            SwaetMood.ApplyUserText(text);
            SwaetEmotionState.ApplyUserText(text);
            SwaetLog.Log($"[心情] {SwaetMood.LogLine()}");
            // ★ 2026-11-22：他来找她说话 = 她此刻的关注点在他身上（想插嘴的劲先落下去）
            SwaetMind.NoteChat();

            // ★ 话题锁（用户 2026-10-03）：「刚和她说完心情不好她马上开始谈图的数据」——
            //   先按他这句话更新话题状态：**关于他自己的事** → 开/续话题锁（暂停游戏数据评价）；
            //   **他自己转回游戏** → 解锁，并把她刚才压着的结算评价补上。
            SwaetTopic.OnUserText(text);

            if (!SwaetTopic.Locked)
                releaseHeldScene();

            // ★ 用户 2026-10-24 第 1 条：**任务识别**。
            //   「你等下别说话 / 你别骂我 / 正经点 / 别追问 / 说短点 / 叫我 xx …」——
            //   规则能一眼认出来的当场处理（零延迟）；认不出的"像要求"的句子，
            //   等会儿在后台走一次小请求兜底（见 Task.Run 里）。
            //   她**不是有求必应**：答不答应由心情 + 关系 + 急不急决定（SwaetRequest.DecideNow）。
            bool inGameplayNow = SwaetPlugin.Instance.Watcher?.InGameplay == true;

            // ★ 2026-10-24（上下文）：「别催了」这种话必须结合**刚才在聊什么**才认得出是催吃饭还是催睡觉。
            //   先把她此刻在聊的话题交出去，再解析要求。
            SwaetRequest.ContextTopic = SwaetContext.TopicOf(memory);

            // ★ 已经按「永久规矩」处理过的句子，不再当短时要求解析（否则「以后别说话」会双重生效）。
            var request = ruleHandled ? null : SwaetRequest.Parse(text);

            if (request != null)
            {
                var how = SwaetRequest.DecideNow(request, config.Favor, inGameplayNow);
                SwaetRequest.Handle(request, how, inGameplayNow);

                if (request.Kind == RequestKind.BeQuiet && how != Compliance.Refuse)
                    QuietFor(request.Seconds);
            }

            // 历史里已经存了主人原话（上面的 AddPlayer）；这里发给接口的是带场景说明的版本，
            // 而 SnapshotForRequest() 会把末尾那条 user 去掉，不会重复。
            //
            // ★ answerMode：他这一句问的是**游戏里的事**（难度/数据/键型/能不能打…）→
            //   **不喂语气样例**、并写死「先答问题、不许扯关系/撒娇」。
            //   用户反馈（2026-10-03）：「和她讨论图的难度时她时不时蹦出一句『才没有更喜欢你』」——
            //   那句正是 `SwaetLines` 里 close 档的样例台词，被当成内容抄进了答案。
            // ★ 2026-11-07：先认「问账号数据」。这种问题**不是**问这张图，
            //   不能因为句子里有「数据 / 多少」就塞谱面上下文（真机就是这么答偏的）。
            bool asksProfile = SwaetRemarkGate.AsksAboutProfile(text);
            bool asksMusicNow = SwaetWeb.LooksLikeLocalMusicQuestion(text);
            bool asksMemoryNow = SwaetWeb.LooksLikeMemoryQuestion(text);

            // ★ 2026-11-14：以前「现在放的什么歌」由代码直接回一句固定句。
            //   现在不再替她回答：播放器状态会作为上下文给她（见下面 asksMusicNow 那段），
            //   由她自己组织一句人话 —— 这就是"已有信息只是让搜索方便"，不是 canned 答案。

            // 更新线程先认一遍好友名字；日志 / API 拉取都在后台做，不能在这儿碰 bindable 列表。
            var friendMatch = SwaetOsuData.FindFriend(text);

            // 不是好友、但句子里点了「Moriko_ 的玩家数据」→ 也按名字拉一次主页。
            string? playerName = friendMatch == null && asksProfile
                ? SwaetOsuData.ExtractPlayerName(text)
                : null;

            if (asksProfile)
            {
                try
                {
                    long profileAge = DateTimeOffset.Now.ToUnixTimeMilliseconds() - (memory?.ProfileUpdatedAt ?? 0);

                    if (memory == null || string.IsNullOrWhiteSpace(memory.Profile) || profileAge > 10 * 60 * 1000)
                        SwaetPlugin.Instance.RefreshProfile(allowFetch: true);
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "刷新账号画像失败（这次先用手上的）");
                }
            }

            // ★ 2026-11-20：问 alpha / technic / 具体键型这些图内硬数据，也算「在问游戏里的事」，
            //   否则谱面数据根本不进上下文，闸门却逼她报数 → 只能回「刚才走神了」。
            bool asksMapFacts = SwaetRemarkGate.AsksAboutMapFacts(text);

            if (asksMapFacts)
                SwaetLog.Log("[聊天] 这句是图内硬数据追问（alpha / 键型 / 档位…）→ 把当前谱面数据带进上下文");

            bool gameQuestion = !asksProfile
                                && (SwaetRemarkGate.AsksAboutGame(text)
                                    || SwaetRemarkGate.AsksAboutSegments(text)
                                    || asksMapFacts);

            // ★ 2026-11-06：先分「谱面推荐 / 音乐推荐 / 其他推荐」。
            //   以前只要句子里有「推荐」就按谱面推荐走，连「推荐一个 nanahira 的歌」
            //   都会去谱库捞候选，然后拿一张 2.67★ 的图硬答。
            var recommendation = RecommendIntent.Classify(text);

            // 音乐请求即使字面上带了「打图」（「推荐一首适合打图的歌」），也不进谱面模式。
            bool structuredAnswer = recommendation != RecommendTarget.Music
                                    && (gameQuestion || recommendation == RecommendTarget.Map);

            // ★ 只有真的在问游戏 / 让推荐谱面时，才把当前谱面 / 难度 / 打图数据塞进 system。
            //   问歌、问作品、聊日常时塞一堆谱面数据，模型就会硬往图上拐。
            bool includeMapContext = structuredAnswer && !asksProfile;

            // ★ 用户 2026-10-24 第 2 条：「根据含有不同信息量的内容，要联系记忆选择回复的长度」。
            //   他丢一个「嗯」和说一大段心事，她回的句子长短必须不一样（真人不会对「嗯」回小作文）。
            int infoScore = SwaetLength.Score(text, memory);
            var (lengthMin, lengthMax) = SwaetLength.Target(infoScore, gameQuestion);

            // 他刚让"别说话" / "夸我" / "骂我" 这种，回一句就够（答应得越干脆越像人）。
            if (request != null && request.Kind == RequestKind.BeQuiet && SwaetRequest.QuietActive)
            {
                infoScore = 0;
                lengthMin = 3;
                lengthMax = 14;
            }
            else if (request != null && request.Kind is RequestKind.Praise or RequestKind.Scold or RequestKind.Comfort)
            {
                infoScore = Math.Min(infoScore, 1);
                lengthMin = 5;
                lengthMax = 28;
            }

            // ★ 2026-11-07 用户建议：正常聊天按信息量给不同的输出额度。
            //   短句不再预留 500 token；数据/账号问题仍给足，避免截断报告。
            bool quietNow = request != null && request.Kind == RequestKind.BeQuiet && SwaetRequest.QuietActive;
            int chatMaxTokens = SwaetTokenBudget.Chat(infoScore, lengthMax,
                                                      structuredAnswer || asksProfile, asksProfile, quietNow);
            // 账号 / 好友 / 推荐难度是**查表就能答**的事实，不需要思维链；
            // 开着思考反而会把 max_tokens 吃光（真机日志里多次出现空正文）。
            bool chatThinking = structuredAnswer && !asksProfile;

            SwaetLog.Log($"[配额] 聊天输出上限 {chatMaxTokens} token"
                         + $"（信息量 {infoScore} / 目标 {lengthMin}~{lengthMax} 字 / 思考={(chatThinking ? "开" : "关")}）");

            // ★ 2026-11-21（用户：聊天弱）：闲聊走轻闸门 ——
            //   只保留 复读 / 长度 / 数字（后面单独跑），客服腔也只提醒一次；
            //   「你说过…」对不上、同一件关心问第二遍，这两类在闲聊里只记日志、不再花一次接口重说，
            //   否则每句都被打磨一遍，语气越来越像客服。
            bool casualChat = !structuredAnswer && !asksProfile && !quietNow && request == null;

            // ★ 话题锁的规矩也进 system：正在聊主人的事时，写死「不许转去聊游戏数据、不许另起话题」。
            string memoryBlock = BuildMemoryBlock(memory, text, includeActivity: includeMapContext);

            // ★ 实时感官自检：这一段**真的进没进**这一轮的 system —— 日志里一眼能看到，
            //   不用等她答错才回头猜（和当年「含难度数据=False」那条自检一个思路）。
            string sensesNow = SwaetSenses.Describe();

            if (sensesNow.Length > 0)
            {
                string[] senseLines = sensesNow.Split('\n');
                SwaetLog.Log($"[感官] 已带进这一轮（{sensesNow.Length} 字）：" +
                             (senseLines.Length > 1 ? senseLines[1].Trim() : "（空）"));
            }
            else
            {
                SwaetLog.Log("[感官] 这一轮没有「此刻」块（没在游戏里 / 刚启动还没采到 / 设置里关了）");
            }
            string topicBlock = SwaetTopic.BuildPromptBlock();

            if (topicBlock.Length > 0)
                memoryBlock = memoryBlock.Length > 0 ? memoryBlock + "\n\n" + topicBlock : topicBlock;

            // ★ 2026-11-07：先判这一句是什么场合，再决定给哪 3 对情境示例。
            var dialogueState = SwaetDialogueState.From(text, inGameplayNow);
            bool simpleGreeting = dialogueState.Intent is DialogueIntent.Greeting or DialogueIntent.Goodnight;

            // 打招呼 / 道别不需要旧话题：真机「在吗」她回「那歌的事是我记岔了」，
            // 就是把上一轮的搜索 / 歌 / 图记忆一起喂进去了。
            if (simpleGreeting)
                memoryBlock = "";

            SwaetLog.Log($"[场合] {dialogueState.LogLine()}");

            string system = Persona.BuildSystem(config.Favor, config.ExtraPersona, memoryBlock,
                                                answerMode: structuredAnswer || asksProfile, state: dialogueState);

            // ★ 主人问数据的**那一刻**，先把「本地难度」补算出来：
            //   两条路的分析都是异步的，他问得快就会拿到空的 —— 实测（用户截图）她因此
            //   编出「rework 难度 7.9057 / 面档 30 级」。这里同步补算（只算 Sunny，毫秒级）。
            try
            {
                SwaetPlugin.Instance.Idle?.EnsureDifficultyReady();
                SwaetPlugin.Instance.Watcher?.EnsureDifficultyReady();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "补算难度失败（已忽略）");
            }

            // ★ 聊天也要知道「他现在在打什么」——键型/进度/连击/准度。
            //   以前只有打图评论的 scene 带这些，聊天完全没有，
            //   主人问「我在打的这张图是什么键型」时她只能打岔（实测踩到）。
            bool asksSegments = SwaetRemarkGate.AsksAboutSegments(text);

            // ★ 2026-12-13：问「这段什么键型」时**只给键型**，不给难度数字。
            //   以前这里一问分段就把带段星/NPS/LN% 的详细表塞进去，还写死「逐段报键型 + 段难度」，
            //   她自然把整份 rework 数据念出来（用户实锤）。
            //   ⚠️ 不要求同时命中 `AsksAboutSegments`：他问「这张图什么键型」时也不能把难度行摆出来。
            bool asksPatternOnly = SwaetRemarkGate.AsksPatternOnly(text);

            string context = includeMapContext
                ? SwaetPlugin.Instance.Watcher?.DescribeCurrentContext(includeKeyTerms: true,
                                                                       includeSegmentData: asksSegments && !asksPatternOnly,
                                                                       includeDifficulty: !asksPatternOnly,
                                                                       currentSegmentOnly: asksPatternOnly
                                                                                           && ChartSegments.AsksCurrentSegment(text)) ?? ""
                : "";

            // ★ 2026-11-14 真机：「现在放的什么歌」被拿去联网搜「现在放的 出处 原曲」，
            //   她只能猜「hajimi 那首」。本地播放器明明知道歌名 / 歌手，直接塞给她。
            if (asksMusicNow)
            {
                var player = SwaetPlugin.Instance.Sidebar?.MusicPlayer;
                string now = player?.DescribeForPrompt() ?? "现在没有本地播放器";

                context += "\n【本地播放器 / 他问的是现在放什么歌】" + now
                           + (player?.IsPlaying == true
                               ? "\n播放器正在放上面这首；直接报歌名和歌手。"
                               : "\n播放器现在**没有在放歌**；如果它是停在某首，就说「现在没放，停在……」。")
                           + "\n**不要联网搜「现在放的什么歌」**，按本地播放器答。";
            }

            if (asksMemoryNow)
            {
                context += "\n【他在考你记性】他问的是**你们刚才的对话**，不是外面的事。"
                           + "按【对话账本 / 短期记忆】里他真说过的原话答，先说那件事本身；"
                           + "**不要联网搜「你记得我刚才说了什么」**。";
            }

            if (!string.IsNullOrWhiteSpace(searchSubject) && SwaetWeb.LooksLikeSourceQuestion(text))
            {
                // 真机：「这首歌出自哪里」——上一轮刚说过「播放器没放歌」，她就反问「哪首歌」。
                // 明确告诉她「这首歌」指当前选中的图 / 正在放的曲，不要反问、不要提播放器。
                context += "\n【他说的「这首歌」= " + searchSubject + "】"
                           + "直接按这个回答；**不要反问他哪首歌**，也不要提「播放器没放」。";
            }

            if (asksLocalMapStyle)
            {
                context += "\n【他要你在谱面库里按曲风 / 相似风格找图】"
                           + "你**没有后台任务**，不能真的“在翻”；不要承诺「等我 / 快好了 / 最后几首」。"
                           + "你只能按谱面标签关键词查：用 [[info: 谱面 <标签>]] 当场查；"
                           + "标签里没有就直说「按曲风筛不了，只能按标签 / 星数 / 键数找」。";
            }

            if (accusedOfLying)
            {
                context += "\n【他抓到你假装在查 / 骗他】先**承认**：你确实没有后台任务，"
                           + "之前说「在翻 / 快好了」是错的；不要反问他「你心里没数」，不要装委屈，"
                           + "也不要把自己说成受害者。然后用一句实话说明你现在真能做什么。";
            }

            // ★ 不在打图时（选歌界面）也要答得出「这张图的数据 / 什么键型」——
            //   以前这段上下文只有 Player 里才有，在选歌界面问数据她手上是空的，只能打岔或瞎编。
            // ★ 2026-12-13：打图时**不要**再叠一份「选中的这张图」——那份带整行难度数据，
            //   问「这段什么键型」时会把 rework 数字又塞回上下文里。
            string selected = includeMapContext && SwaetPlugin.Instance.Watcher?.InGameplay != true
                ? SwaetPlugin.Instance.Idle?.DescribeSelectedMap(includeDifficulty: !asksPatternOnly) ?? ""
                : "";

            if (selected.Length > 0)
                context = context.Length > 0 ? context + "\n" + selected : selected;

            // ★ 他**自报的水平**（设置里的米/面段位）+ 这张图对他难不难。
            //   用户反馈（2026-10-02）：「问她自己的设置里填写的水平她不懂」——
            //   因为这段数据以前只活在一句内部提醒里，**根本没进过聊天上下文**。
            //
            //   ⚠️ 真机实锤（2026-10-02 15:20）：这两条路取到的报告以前**不核对是哪张图的**
            //      （`report` 是带粘性的缓存），于是主人选着《Fractured Angel》问难度，
            //      她答的是上一张《Hitsugi to Futago ~ Epsilon ~》。现在两个 getter 都会核对指纹，
            //      对不上就是 null —— 这时**明确告诉她"没算出来"**（留空的话她只会去翻历史）。
            //
            //   ⚠️ 还有一条更隐蔽的：**打图那条路的对象在离开 Player 之后不会立刻清空** ——
            //      在选歌界面里问难度时，`Watcher` 手里可能还是「刚打完的那张」，
            //      它的指纹当然对得上它自己 → 于是把**上一张打过的图**的数报给现在选中的图。
            //      所以这里**按场景选一边**：在打图就用打图那条路，其余一律以选歌那边为准，
            //      只允许"两条路指向同一张图"时才互相兜底。
            var watcher = SwaetPlugin.Instance.Watcher;
            var idle = SwaetPlugin.Instance.Idle;

            bool playing = watcher?.InGameplay == true;

            string idleKey = idle?.CurrentMapKey ?? "";

            MapDifficultyReport? mapReport = playing ? watcher!.CurrentDifficulty : idle?.CurrentDifficulty;

            string currentMapName = playing ? watcher!.CurrentMapName : (idle?.CurrentMapName ?? "");

            if (mapReport == null)
            {
                // 兜底：另一条路手上那份，**必须和当前这张图的指纹一致**才认（防止跨图串数据）
                var other = playing ? idle?.CurrentDifficulty : watcher?.CurrentDifficulty;

                if (other != null && idleKey.Length > 0 && other.Key == idleKey)
                {
                    mapReport = other;

                    if (currentMapName.Length == 0)
                        currentMapName = other.MapName;
                }
            }

            if (currentMapName.Length == 0)
                currentMapName = playing ? (watcher?.CurrentMapName ?? "") : (idle?.CurrentMapName ?? "");

            // ★ 2026-11-07：分段数据不再「只有他问才临时去算」。
            //   只要这一轮带谱面上下文，就先把**紧凑的逐段备查表**放进来：
            //   段号 / 时间 / 键型 / 段 rework / NPS / LN 占比。
            //   他没有问分段时，提示词写死「别主动背数字」；问到了就直接查这份，
            //   不会出现「先说不懂、换个问法又能报出来」的割裂。
            // ⚠️ 放在 `includeMapContext` 之外：他聊别的、或者让她「你去看一下」时，
            //   谱面分段数据**仍然在手上**，只是提示词要求她别主动背。
            //   只在「聊主人的私事」时不塞（避免她拐回游戏），音乐/其它推荐时也不塞。
            bool keepSegmentIndex = !asksProfile
                                    && !SwaetTopic.Locked
                                    && recommendation is RecommendTarget.None or RecommendTarget.Map;

            if (keepSegmentIndex && mapReport != null && !asksSegments)
            {
                string segmentIndex = MapDifficulty.DescribeSegmentsForPrompt(mapReport);

                if (segmentIndex.Length > 0)
                    context = context.Length > 0 ? context + "\n" + segmentIndex : segmentIndex;
            }

            // 他明确问「分段 / 哪段难 / 第几段」时，再补分段材料：
            //   • 问的是键型 → 只给这一段（或整张分段）的键型 + 手感，**不带数字**；
            //   • 问的是难度 / 星数 / 分段 rework → 才给带段星 / NPS / 占比的详细表。
            if (includeMapContext && mapReport != null && asksSegments)
            {
                double? gameplayMs = watcher?.InGameplay == true ? watcher.LivePlaySeconds * 1000.0 : null;
                string segmented = MapDifficulty.DescribeSegmentsForData(mapReport,
                                                                        includeNumbers: !asksPatternOnly,
                                                                        nowMs: gameplayMs,
                                                                        userText: text);

                if (segmented.Length > 0)
                    context = context.Length > 0 ? context + "\n" + segmented : segmented;
            }

            var levelSelf = PlayerLevel.FromConfig(config);

            // ★ 他问键型 / 这段怎么打时，别把「这张图的 rework 难度」也摆在她面前 ——
            //   数据在手她就会顺手报（用户 2026-12-13 实锤）。
            string levelBlock = includeMapContext && !asksPatternOnly
                ? PlayerLevel.DescribeForChat(mapReport, levelSelf)
                : "";

            if (includeMapContext && mapReport == null && currentMapName.Length > 0)
                levelBlock += "\n" + MapDifficulty.UnknownForChat(currentMapName, watcher?.InGameplay == true);

            if (levelBlock.Length > 0)
                context = context.Length > 0 ? context + "\n" + levelBlock : levelBlock;

            // ★ 2026-11-07：他问账号数据时，**明确把它和「这张图」分开**。
            //   账号块本身已经在记忆里（不可丢），这里再贴近当前问题放一份：
            //   旧历史里她说过「账号摸不着 / 只读得到屏幕」，必须用这一轮的最新块盖过去。
            // ★ 2026-11-08：osu 聊天 / 频道 / 本地谱面列表也可能是他问的对象。
            //   这两类不塞进“账号”那一路，单独取相关的一段。
            if (!asksProfile && SwaetRemarkGate.AsksAboutOsuChat(text))
            {
                string chatBlock = SwaetOsuData.ChatDossier("聊天");

                if (chatBlock.Length > 0)
                    context = context.Length > 0 ? context + "\n" + chatBlock : chatBlock;
            }

            if (!asksProfile && SwaetRemarkGate.AsksAboutBeatmapList(text))
            {
                // 预加载只给「列表概览」；具体找图让她用 [[info: 谱面 6星 4K 叠]] 带查询词再查。
                string mapBlock = SwaetOsuData.BeatmapDossier("谱面列表");

                if (mapBlock.Length > 0)
                    context = context.Length > 0 ? context + "\n" + mapBlock : mapBlock;
            }

            if (asksProfile)
            {
                // 问个人信息 / 好友名单时，光靠 pp 那行不够：把主页字段、入坑时间、好友都带上。
                // 其它账号问题（pp / 排名 / 推荐难度）仍用紧凑画像，避免整块资料挤占上下文。
                string account = SwaetRemarkGate.AsksAboutPersonalInfo(text)
                    ? SwaetOsuData.ProfileDossier()
                    : memory?.ProfileBlock() ?? "";

                if (text.Contains("好友", StringComparison.Ordinal))
                {
                    string friendList = SwaetOsuData.FriendsDossier(text);

                    if (friendList.Length > 0)
                        account = account.Length > 0 ? account + "\n" + friendList : friendList;
                }

                string accountPrompt;

                if (account.Length > 0)
                {
                    accountPrompt = "【他这一句问的是**账号数据**（pp / 排名 / 时长 / 统计），不是这张图】\n"
                                    + "下面是从**这台机子的 osu! 登录账号**读到的，**不是屏幕、不是截图**；直接照下面回答：\n"
                                    + account + "\n"
                                    + "⚠️ 他问 pp 就报 pp，问排名就报排名；**不许**拿这张图的 rework / 星数 / 键型顶。\n"
                                    + "⚠️ 历史里（甚至【你们此刻正在聊的话题】里）你刚说过「看不到账号 / 摸不着 / 只读得到屏幕」——"
                                    + "那句作废，是上一轮答错了；这一轮以这段为准，别再重复那句。";
                }
                else
                {
                    accountPrompt = "【他这一句问的是**账号数据**（pp / 排名 / 时长 / 统计），不是这张图】\n"
                                    + "你这边这一轮还没读到账号数据；直接说「这边还没拉回来，等我一下」，"
                                    + "**不许**说「只看得到屏幕 / 账号摸不着」——账号数据是本地能读的，只是这次还没回来。";
                }

                context = context.Length > 0 ? context + "\n" + accountPrompt : accountPrompt;
            }

            // ★ 「推荐一张图打」——她以前手上只有"现在选中的这张"，只能绕着它说（用户 2026-10-03：
            //   「我让她给我推荐一张图打时，她直接按照当前选的谱难度来推荐了，不像真人的回复」）。
            //   现在真去**他自己的谱库**里捞候选（MapLibrary），只让她从那份列表里挑。
            var candidates = new List<MapLibrary.Candidate>();
            var mapRequest = recommendation == RecommendTarget.Map ? SwaetRequest.ParseMapRequest(text) : default;
            bool wantRecommend = recommendation == RecommendTarget.Map;
            bool libraryReadable = true;

            if (wantRecommend)
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();

                    var (starCenter, keys) = MapLibrary.CurrentSelection(SwaetPlugin.Instance.Game);

                    // ★ 2026-11-14 真机：当前选中的是 dummy「peppy」（0★ / 5K）时，
                    //   推荐中心变成 0★、键数 5K，结果推了一张 5K 图。没有当前图数据时，
                    //   用账号画像里的推荐难度 / 主键数兜底。
                    if (starCenter < 0.5)
                    {
                        double? rec = SwaetProfileAnswer.RecommendedStar(memory?.Profile);
                        int prefKeys = SwaetProfileAnswer.PreferredKeys(memory?.Profile);

                        if (rec is > 0)
                            starCenter = Math.Clamp(rec.Value, 1, 9);

                        if (prefKeys > 0)
                            keys = prefKeys;

                        SwaetLog.Log($"[推荐] 当前图没有星数 → 用账号兜底：{starCenter:F2}★ / {keys}K");
                    }

                    // ★ 用户 2026-10-24 真机：「适合我水平的切图」不能只按现在选中的星数。
                    //   他自报的水平比这张高 → 候选中心往上抬一点；低 → 往下压一点。
                    if (mapRequest.SuitSelf && mapReport != null)
                    {
                        var cmp = PlayerLevel.CompareTo(mapReport, levelSelf);

                        if (cmp.Ok)
                        {
                            double shift = Math.Clamp(cmp.Diff * 0.25, -1.2, 1.2);
                            starCenter = Math.Clamp(starCenter + shift, 1, 9);
                        }
                    }

                    // 他点名了 4K/7K 就用他的；没说就用现在选的
                    if (mapRequest.Keys > 0)
                        keys = mapRequest.Keys;

                    libraryReadable = GameplayWatcher.ReadMember(SwaetPlugin.Instance.Game, "BeatmapManager") != null;

                    candidates = MapLibrary.FromGame(SwaetPlugin.Instance.Game, idleKey, starCenter, keys,
                                                     mapRequest.LevelStar, mapRequest.Pattern);

                    sw.Stop();

                    SwaetLog.Log($"[任务] 推荐：" +
                                 $"{(mapRequest.LevelLabel.Length > 0 ? mapRequest.LevelLabel : "没点档位")}"
                                 + $"{(mapRequest.Pattern.Length > 0 ? " / " + mapRequest.Pattern : "")}"
                                 + $"{(mapRequest.Keys > 0 ? " / " + mapRequest.Keys + "K" : "")}"
                                 + $" → 星数粗筛中心 {mapRequest.LevelStar:F2}★（现在这张 {starCenter:F2}★ / {keys}K）");

                    SwaetLog.Log($"[推荐] 从谱库里捞出 {candidates.Count} 个候选" +
                                 $"（耗时 {sw.ElapsedMilliseconds} ms）：" +
                                 string.Join("、", candidates.ConvertAll(c => c.Name)));
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "[推荐] 捞候选失败（这次不推荐了）");
                    libraryReadable = false;
                }

                string block = MapLibrary.Describe(candidates, libraryReadable, mapRequest);

                if (block.Length > 0)
                    context = context.Length > 0 ? context + "\n" + block : block;
            }

            // ★ 记住她这一轮推荐过哪几张（按顺序）——他说「第二个 / 刚才那张 / 就它」时，
            //   <see cref="SwaetContext"/> 会把顺序摆回她眼前，不让她重新乱推荐。
            if (wantRecommend)
            {
                if (candidates.Count > 0)
                    SwaetContext.SetLastRecommendation(candidates.ConvertAll(c => c.Name));
                else
                    SwaetContext.Reset();
            }

            // ★ 不把谱库模板套到别的推荐上。这里只说明「他真正要的是什么」，
            //   不给固定句式，也不替她编答案。
            if (recommendation == RecommendTarget.Music)
            {
                // 不要让她把上一轮推荐过的谱面当成「刚才说的歌」。
                SwaetContext.Reset();
                context += "\n【意图】他这句话是在问歌 / 音乐，不是让你推荐谱面。"
                           + "按他问的歌手 / 曲风 / 歌单直接回答；不要提谱库候选、星数、键数。";
            }
            else if (recommendation == RecommendTarget.Other)
            {
                SwaetContext.Reset();
                context += "\n【意图】他这句话是让你推荐别的东西，不是谱面。"
                           + "听清楚他要的是游戏 / 吃的 / 作品还是别的，直接回答，不要套谱面推荐。";
            }

            // ★ 2026-10-24 真机：他已经打到 1:22 了才说「我开一把」，她回「开吧」——
            //   光有「画面：正在打」还不够，得把**这句话和画面冲突**点出来。
            if (playing && System.Text.RegularExpressions.Regex.IsMatch(
                    text, "开一把|开一局|开始|开图|打一把|来一把|开了|重开"))
            {
                context += "\n【他已经在打了】他这句说「开一把 / 开始」，但游戏里这一把**已经在进行**。"
                           + "别回「开吧 / 开始吧」；按「你已经在打了」接，可以问他是不是要重开 / 下一把。";
            }

            if (quote != null && !string.IsNullOrWhiteSpace(quote.Content))
            {
                string quoted = quote.Content.Replace('\n', ' ').Trim();

                if (quoted.Length > 240)
                    quoted = quoted[..240] + "…";

                string who = quote.IsUser ? "主人自己" : "你";

                context += "\n【他刚刚引用了这一句】" + who + "说：「" + quoted + "」\n"
                           + "这一轮必须明显接着这句说：先回应被引用的内容，再回答他新说的话；"
                           + "不要抛开它另起话题，也不要把原话一字不差地复述一遍。";

                SwaetLog.Log($"[引用] 本轮围绕「{(quoted.Length > 40 ? quoted[..40] + "…" : quoted)}」回答");
            }

            if (anaphoraTalk)
            {
                string prev = (lastAssistant ?? "").Replace('\n', ' ').Trim();

                if (prev.Length > 240)
                    prev = prev[..240] + "…";

                if (prev.Length > 0)
                {
                    context += "\n【他问的是你上一句】你上一句说：「" + prev + "」\n"
                               + "先解释这句话里的意思 / 那个词，或者换个更简单的说法；"
                               + "**不要联网搜「这句话什么意思」**，不要提当前图 / 歌 / 难度；"
                               + "解释词义时只说意思和日常用法，**不许编出处 / 作者 / 影视角色 / 歌词**。";
                }
                else
                {
                    context += "\n【他没听懂 / 在追问】先问清楚是哪一句，再用大白话解释；"
                               + "不要联网搜「这句话什么意思」，也不要提当前图 / 歌。";
                }

                SwaetLog.Log($"[对话] 他在追问上一句 → 不走联网，带着上一句解释（{prev.Length} 字）");
            }

            // 打招呼 / 道别不塞当前图 / 歌 / 段位上下文：就回一句，别提前面的事。
            if (simpleGreeting)
                context = "";

            if (context.Length > 0)
            {
                system += "\n\n" + context;
                string whichMap = mapReport != null
                    ? mapReport.MapName
                    : (currentMapName.Length > 0 ? currentMapName + "（这张没算出难度，她只能说不知道）" : "（读不到图名）");

                SwaetLog.Log($"[聊天] 已带上{(includeMapContext ? "当前谱面/打图" : "当前意图")}上下文（{context.Length} 字，" +
                             $"含难度数据={context.Contains("rework 难度")}，这张图={whichMap}）：" +
                             context.Split('\n')[0]);
            }

            string user = Persona.BuildChatUser(text, recommend: wantRecommend,
                                                gameData: structuredAnswer && recommendation != RecommendTarget.Music);

            // ★ 联网检索结果（如果他明说"搜一下"）当上下文带进去，并标记"这一轮真的查过"
            bool searched = false;
            bool infoUsed = false;

            if (!string.IsNullOrEmpty(searchBlock))
            {
                system += "\n\n" + searchBlock;
                // ★ 2026-11-14：真机自测里「这首歌出自哪里」只回了作者，没回答出处。
                //   检索结果已经给了来源，就把「问什么必须答什么」写死，别只丢一个名字。
                system += "\n\n【这一轮已经联网查过】先按上面的结果**直接回答他问的那件事**："
                          + "问出处 / 来源，必须说出结果里的作品 / 来源名；"
                          + "如果结果只给了作者 / 歌手，就如实说「只查到是 X 写的，出处没查到」，不要只丢一个名字。"
                          + "**不要反问他「你是说……吧」**；按当前曲目 / 结果直接答。"
                          + "回答仍用你自己的语气，别把检索块念出来。";
                searched = true;
                SwaetLog.Log("[搜索] 已把检索结果带进这一轮（只能用结果里的内容，不许补细节）");
            }

            // 日常闲聊 16 条，问数据 / 账号 / 谱面时 24 条（多留一点“刚才那张”的上下文）。
            int historyLimit = SwaetTokenBudget.History(includeMapContext || asksProfile);

            // ★ 2026-11-14 真机：「在吗」她回「刚那歌名我瞎说的吧」——把上一轮的
            //   搜索 / 歌 / 图旧事带进来了。打招呼 / 道别不需要历史，一条都不带。
            if (dialogueState.Intent is DialogueIntent.Greeting or DialogueIntent.Goodnight)
                historyLimit = 0;

            var history = memory?.SnapshotForRequest(historyLimit) ?? new List<ChatMessage>();

            // ★ 「她以前说过、而这一次**没给过她**的英文词」= 多半是**别的图的名字**
            //   （真机实锤：`Murumo's Hard` 被她换了三张图还在复述）。
            //   ① 这些旧回答这次**干脆不发**（留着只会当范文被她抄）；
            //   ② 她这次要是又说了这些词，闸门会拦下重说（见 enforceNumberGate 的 staleName）。
            string allowedForNames = system + "\n" + user;

            var staleNames = SwaetStaleNameGate.StaleWords(
                history.Where(m => !m.IsUser).Select(m => m.Content), allowedForNames);

            if (staleNames.Count > 0)
            {
                // ★ 用户 2026-10-24（上下文）：以前这里整条 RemoveAll —— 下一句主人说「这张？」/
                //   「就它」时，前面她推荐的那句已经没了，接不上。现在**原位换成占位句**：
                //   轮次还在，名字一个字不留。
                int replaced = 0;

                foreach (var m in history)
                {
                    if (m.IsUser || !SwaetStaleNameGate.ShouldDrop(m.Content, staleNames))
                        continue;

                    m.Content = SwaetStaleNameGate.Placeholder;
                    replaced++;
                }

                if (replaced > 0)
                    SwaetLog.Log($"[记忆] 把 {replaced} 条提到别的图的旧回答换成了占位句" +
                                 $"（那些名字这次没给过她：{string.Join("、", staleNames.Take(5))}）");
            }

            // ⚠️ 聊天温度也要压：用户截图（2026-10-02）里温度 1.3 时她答难度答出
            //    「去哪看的龙星群这类循环少女手百」这种谁也读不懂的句子。
            //    评论早就有这个上限了，聊天一直沿用玩家设置 —— 现在两条路统一。
            double chatTemperature = Math.Min(Math.Max(0.2, config.ChatTemperature), read_comment_temperature_cap);

            // 聊天温度的上限只提示一次
            if (config.ChatTemperature > read_comment_temperature_cap && !chatTemperatureCapLogged)
            {
                chatTemperatureCapLogged = true;
                SwaetLog.Log($"聊天温度也按「读得懂优先」压到 {read_comment_temperature_cap:F1}" +
                             $"（设置里是 {config.ChatTemperature:F2}；评论一直是这个上限）");
            }

            Busy = true;

            // ★ 用户 2026-10-24「实时感官」：他这句话**让她看屏幕**（「你看看」「截图」「画面」…）
            //   → 真的截一张，图片跟这一轮请求一起发出去（不是定时读图，只在这一下花图片 token）。
            //   冷却 15 秒：他连问几句「看看」也不会连截好几张。
            bool wantLook = !dryRun && config.LiveSenses && config.LookInChat
                            && SwaetSenses.AskedToLook(text)
                            && Environment.TickCount64 - lastChatLookAt > 15_000;

            if (wantLook)
                lastChatLookAt = Environment.TickCount64;

            // ★ 他在问数据、而她这条答砸了（编数 / 念了历史里别的图的档位）时的**确定性回答**：
            //   由代码把这张图的数据如实报出来（用户要求「如实报、不许修饰」）——
            //   宁可机械一句，也绝不把别的图的数据说成现在这张图的。
            //   他只是感慨（不算问数据）→ 这里给 null，走原来的"走神了"兜底。
            string? honestAnswer = null;

            Task.Run(async () =>
            {
                // 截图先做（异步等它，不卡更新线程）；没截到就按「没看见」处理，不许她硬编。
                string? picture = null;

                if (wantLook)
                {
                    try
                    {
                        picture = await (SwaetPlugin.Instance.Idle?.CaptureForChatAsync(token)
                                         ?? Task.FromResult<string?>(null)).ConfigureAwait(false);
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[感官] 聊天截图失败（这一句按没看见处理）");
                    }

                    if (picture == null)
                        SwaetLog.Log("[感官] 他想让她看，但这次没截到图 → 告诉她「没看见」，不许硬编");
                    else
                        SwaetLog.Log($"[感官] 这一轮带图（{picture.Length / 1024} KB，界面={SwaetSenses.CurrentScreenLabel}）");
                }

                // ★ 用户 2026-10-24 第 1 条：规则没认出来、但**看起来像要求**的句子
                //   → 一次小请求抽 JSON（失败就当普通聊天，不影响这一轮）。
                if (request == null && !dryRun && SwaetRequest.LooksLikeRequest(text))
                {
                    var guessed = await SwaetRequest.InterpretAsync(client, text, token).ConfigureAwait(false);

                    if (guessed != null)
                    {
                        var how = SwaetRequest.DecideNow(guessed, config.Favor, inGameplayNow);
                        SwaetRequest.Handle(guessed, how, inGameplayNow);

                        if (guessed.Kind == RequestKind.BeQuiet && how != Compliance.Refuse)
                            post(() => QuietFor(guessed.Seconds));
                    }
                }

                // ★ 第 3 条：把「刚才说过 / 做过什么」和"别重复"的清单带上；
                //   第 2 条：这一句该说多长；第 1 条：他刚才的要求（含这一句的处理结果）。
                string extras = SwaetContinuity.BuildBlock(memory);

                // ★ 2026-11-20：把刚才查到的网页（标题 + 链接）也带上，他追问「网址」时她能直接贴。
                string sourcesBlock = SwaetWeb.BuildSourcesBlock();

                if (sourcesBlock.Length > 0)
                    extras = extras.Length > 0 ? extras + "\n\n" + sourcesBlock : sourcesBlock;

                bool continuePrevious = SwaetContinuity.IsShortAck(text);

                if (continuePrevious)
                    SwaetLog.Log("[接话] 他这句是短应声（嗯 / 好 / 继续）→ 带上你上一条的完整方案，接着说下去");
                string behaviorBlock = SwaetBehavior.PromptBlock();
                string requestBlock = SwaetRequest.BuildPromptBlock();
                string lengthBlock = SwaetLength.BuildPromptBlock(infoScore, lengthMin, lengthMax, continuePrevious);

                // ★ 2026-11-22（用户：「什么词该说/不该说，什么时候该做什么」）：
                //   永久规矩进这一轮的 system；他刚定/刚取消那条的说明也带上（TakeNote 只出一次）。
                string rulesBlock = SwaetRules.BuildPromptBlock();
                string ruleNote = SwaetRules.TakeNote();

                if (ruleNote.Length > 0)
                    rulesBlock = rulesBlock.Length > 0 ? rulesBlock + "\n\n" + ruleNote : ruleNote;

                foreach (string part in new[] { behaviorBlock, requestBlock, lengthBlock, rulesBlock })
                {
                    if (string.IsNullOrWhiteSpace(part))
                        continue;

                    extras = extras.Length > 0 ? extras + "\n\n" + part : part;
                }

                string systemThis = system;

                if (extras.Length > 0)
                    systemThis += "\n\n" + extras;

                // ★ 2026-11-08：他点名某个好友（「Moriko_ 的玩家数据」）时，
                //   本地好友列表只有基础字段，这里按需拉一次对方主页，补上 pp / 排名 / 地图数。
                bool wantFriendProfile = friendMatch != null
                                         && (asksProfile
                                             || SwaetRemarkGate.AsksAboutPersonalInfo(text)
                                             || text.Contains("玩家", StringComparison.Ordinal)
                                             || text.Contains("用户", StringComparison.Ordinal)
                                             || text.Contains("资料", StringComparison.Ordinal)
                                             || text.Contains("数据", StringComparison.Ordinal)
                                             || text.Contains("pp", StringComparison.OrdinalIgnoreCase)
                                             || text.Contains("排名", StringComparison.Ordinal));

                string friendBlock;

                if (wantFriendProfile && friendMatch != null)
                {
                    friendBlock = await SwaetOsuData.FriendProfileAsync(friendMatch, token).ConfigureAwait(false);
                }
                else if (playerName != null)
                {
                    SwaetLog.Log($"[资料] 他提到了非好友玩家「{playerName}」，拉一次主页…");
                    friendBlock = await SwaetOsuData.PlayerProfileAsync(playerName, token).ConfigureAwait(false);
                }
                else
                {
                    friendBlock = "";
                }

                if (friendBlock.Length > 0)
                {
                    systemThis += "\n\n" + friendBlock;
                    SwaetLog.Log($"[好友] 资料块（{friendBlock.Length} 字）：{friendBlock.Split('\n')[0]}");
                }

                if (picture != null)
                    systemThis += "\n\n" + SwaetSenses.LookNote();
                else if (wantLook)
                    systemThis += "\n\n" + SwaetSenses.LookFailedNote();

                // ★ 2026-11-14：聊天主路径换成**她自己的工具循环**。
                //   她第一轮自己决定查不查；查了就把结果还给她，她可以继续查 / 打开网页 / 查本地，
                //   最后自己组织答案。这里不再由插件预先搜好、再把 canned 结果塞进 system。
                SwaetReply? reply;
                SwaetAgentTurn? agentTurn = null;

                if (picture != null)
                {
                    // 带图这一轮走原来的单次多模态请求：图 + 工具循环混在一起会把图片消息挤掉。
                    reply = await client.AskAsync(systemThis, history, user, token, chatTemperature, picture,
                                                  origin: "聊天·看图",
                                                  maxTokens: chatMaxTokens, thinking: chatThinking).ConfigureAwait(false);
                }
                else
                {
                    var toolbox = new SwaetToolbox(config, memory, text,
                                                   (m, q, ct) => readInfoAsync(m, q, ct, toolMode: true));

                    agentTurn = await SwaetAgent.RunAsync(
                        systemThis, history, user,
                        (sys, msgs, ct, mt, think) => client.AskAsync(sys, msgs, "", ct, chatTemperature, null,
                                                                      "聊天·工具", mt, think, appendUser: false),
                        toolbox.RunAsync, token,
                        maxRounds: Math.Clamp(config.AgentMaxToolRounds, 1, 8),
                        fallbackQuery: fallbackQuery,
                        finalMaxTokens: Math.Max(chatMaxTokens, 400),
                        finalThinking: chatThinking).ConfigureAwait(false);

                    reply = agentTurn.Reply;

                    if (agentTurn.Rounds > 1 || agentTurn.UsedSearch || agentTurn.UsedLocal || agentTurn.UsedFetch)
                    {
                        SwaetLog.Log($"[工具] 这一轮 {agentTurn.Rounds} 次模型调用："
                                     + $"搜索 {agentTurn.Searches.Count} 次 / 网页 {agentTurn.Fetches.Count} 次 / "
                                     + $"本地 {agentTurn.LocalQueries.Count} 次"
                                     + (agentTurn.ForcedSearch ? "（最后一次是兜底查的）" : ""));
                    }

                    // 打开网页也算真的查过（后面「声称查过」闸门 / 数字允许集合都按这个算）
                    searched = agentTurn.UsedSearch || agentTurn.UsedFetch;
                    infoUsed = agentTurn.UsedLocal;

                    foreach (string q in agentTurn.Searches)
                        SwaetContinuity.Note($"上网查了「{q}」");

                    foreach (string u in agentTurn.Fetches)
                        SwaetContinuity.Note($"看了网页「{u}」");
                }

                if (friendMatch != null && reply != null)
                    SwaetLog.Log($"[好友] 模型回答（{reply.Text.Length} 字）：{reply.Text}");

                // ★ 她自己想看一眼（[[look]]）：截一张，让她**重说** —— 重说这一遍才算数。
                //   和上面的「他让她看」互斥：这一轮已经带图了就不再截第二张。
                //   ⚠️ 同样限流 15 秒：模型可能把 [[look]] 当成口头禅，不拦的话每句都截一张图（真金白银）。
                if (!searched && picture == null && reply?.WantLook == true && agentTurn?.UsedLook != true
                    && config.LiveSenses && config.LookInChat
                    && Environment.TickCount64 - lastChatLookAt > 15_000)
                {
                    lastChatLookAt = Environment.TickCount64;

                    try
                    {
                        var shot = await (SwaetPlugin.Instance.Idle?.CaptureForChatAsync(token)
                                          ?? Task.FromResult<string?>(null)).ConfigureAwait(false);

                        if (shot != null)
                        {
                            string withLook = systemThis + "\n\n" + SwaetSenses.LookNote(selfAsked: true);

                            var again = await client.AskAsync(withLook, history, user, token, chatTemperature, shot,
                                                              origin: "聊天·她要看",
                                                              maxTokens: chatMaxTokens, thinking: chatThinking).ConfigureAwait(false);

                            if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                            {
                                reply = again;
                                picture = shot;
                                systemThis = withLook;
                                SwaetContinuity.Note("看了你的屏幕");
                            }
                        }
                        else
                        {
                            SwaetLog.Log("[感官] 她打了 [[look]]，但这次没截到图 → 让她接着说（不许硬说看见了）");

                            string failedSystem = systemThis + "\n\n" + SwaetSenses.LookFailedNote();

                            var again = await client.AskAsync(failedSystem, history, user, token, chatTemperature, null,
                                                              origin: "聊天·看失败重说",
                                                              maxTokens: chatMaxTokens, thinking: chatThinking).ConfigureAwait(false);

                            if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                            {
                                reply = again;
                                systemThis = failedSystem;
                            }
                        }
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[感官] 她想看一眼但截图失败（这一句就当没看见）");
                    }
                }

                // ★ 2026-11-08：她可以要求**查本地资料**（[[info: …]]），不再对没预置的问题
                //   直接说「我这里没有」。资料卡包含账号 / 推荐难度 / 好友 / 当前图与歌 / 曲库歌单；
                //   只把真实读到的摆给她，不替她写答案。
                string? wantInfo = reply?.Info;

                if (agentTurn == null && !searched && wantInfo != null && wantInfo.Length > 1)
                {
                    SwaetLog.Log($"[资料] 她要求查本地资料「{wantInfo}」");

                    string infoBlock = await readInfoAsync(memory, wantInfo, token).ConfigureAwait(false);

                    if (infoBlock.Length > 0)
                    {
                        string infoSystem = systemThis + "\n\n" + infoBlock;

                        var again = await client.AskAsync(infoSystem, history, user, token, chatTemperature, picture,
                                                          origin: "聊天·查资料重说",
                                                          maxTokens: chatMaxTokens, thinking: chatThinking)
                            .ConfigureAwait(false);

                        if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                        {
                            reply = again;
                            systemThis = infoSystem;
                            infoUsed = true;
                            SwaetLog.Log($"[资料] 本地资料已带进这一轮（{infoBlock.Length} 字），她重说了");
                        }
                    }
                    else
                    {
                        SwaetLog.Warn("[资料] 本地资料没读出来（这一轮按原回答继续，让她如实说没查到）");
                    }
                }

                // ★ 用户 2026-10-04：联网搜索的**第二条路** —— 她自己要求查（[[search: …]]）：
                //   去搜一次，然后把结果喂回去让她**重说**（重说这一遍才算数）。
                string? wantSearch = reply?.Search;

                if (agentTurn == null && !searched && wantSearch != null && wantSearch.Length > 1 && config.WebSearchEnabled)
                {
                    try
                    {
                        string block = await SwaetWeb.ResearchAsync(config, wantSearch, text, token).ConfigureAwait(false);
                        SwaetLog.Log($"[搜索] 她自己要求查「{wantSearch}」→ 资料 {block.Length} 字"
                                     + (block.Contains("换了个问法", StringComparison.Ordinal) ? "（换了角度）" : ""));

                        string userWithResults = user + "\n\n" + block;
                        var again = await client.AskAsync(systemThis, history, userWithResults, token, chatTemperature,
                                                          origin: "聊天·查完重说",
                                                          maxTokens: chatMaxTokens, thinking: chatThinking)
                            .ConfigureAwait(false);

                        if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                        {
                            reply = again;
                            user = userWithResults;   // 让闸门的"允许集合"也把检索结果算进去
                            searched = true;
                            SwaetContinuity.Note($"上网查了「{wantSearch}」");
                        }
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[搜索] 她自己要求的检索失败（这次就如实说查不到）");
                    }
                }

                // ★ 2026-11-14：她没查却说「我查了一下 / 网上说」，或者直接说「搜不到」——
                //   以前聊天这条路只提醒模型，不会真的去搜，用户看到的就是「明明能搜却不搜」。
                //   这里当场补一次真实检索，再让她基于结果重说。
                if (!searched && config.WebSearchEnabled && reply != null
                    && (SwaetWeb.ClaimsSearch(reply.Text) || SwaetWeb.LooksLikeSearchRefusal(reply.Text)))
                {
                    string retryQuery = SwaetWeb.QueryFromUserText(text, searchSubject) ?? "";

                    if (retryQuery.Length < 2)
                        retryQuery = SwaetWeb.BuildFollowUpQuery(text, lastUser, lastAssistant) ?? "";

                    if (retryQuery.Length < 2)
                        retryQuery = SwaetWeb.BuildQuery(text, searchSubject, text);

                    if (retryQuery.Length >= 2)
                    {
                        try
                        {
                            SwaetLog.Log($"[搜索] 她声称查过 / 说搜不到但这一轮没搜 → 补搜「{retryQuery}」");

                            string block = await SwaetWeb.ResearchAsync(config, retryQuery, text, token).ConfigureAwait(false);

                            string withResults = systemThis + "\n\n" + block;
                            var again = await client.AskAsync(withResults, history, user, token, chatTemperature,
                                                              origin: "聊天·补搜重说",
                                                              maxTokens: chatMaxTokens, thinking: chatThinking)
                                .ConfigureAwait(false);

                            if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                            {
                                reply = again;
                                systemThis = withResults;
                                searched = true;
                                SwaetContinuity.Note($"上网查了「{retryQuery}」");
                                SwaetLog.Log($"[搜索] 补搜后重说：资料 {block.Length} 字");
                            }
                        }
                        catch (Exception e)
                        {
                            SwaetLog.Warn(e, "[搜索] 补搜失败（这一句按原回答继续）");
                        }
                    }
                }

                // ★ 2026-11-14 真机：她连续几分钟「在翻 / 快好了 / 就差最后两首」，
                //   但这一轮既没联网、也没查本地资料 —— 没有后台任务，只是拿假进度拖人。
                // ★ 2026-11-21（用户：「不要触发定式回答」「结合记忆和上一句」）：
                //   以前这里直接换成写死的「我这边没法在后台一直弄这个」。
                //   现在先让她带着上下文**自己重说一句**；只有接口失败才用罐头兜底。
                if (accusedOfLying && reply != null && SwaetPromiseGate.IsDefensive(reply.Text))
                {
                    SwaetLog.Log("[诚实] 他被抓包后她还在嘴硬 → 让她自己先认，再说能做什么");

                    try
                    {
                        var apologyAgain = await client.AskAsync(
                                systemThis + "\n\n" + SwaetPromiseGate.ApologyHint(asksLocalMapStyle),
                                history, user, token, chatTemperature, picture,
                                origin: "聊天·认错重说", maxTokens: Math.Max(chatMaxTokens, 220), thinking: chatThinking)
                            .ConfigureAwait(false);

                        if (apologyAgain != null && !string.IsNullOrWhiteSpace(apologyAgain.Text))
                            reply = apologyAgain;
                        else
                            reply.Text = SwaetPromiseGate.Apology(asksLocalMapStyle);
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[诚实] 认错重说失败（用兜底）");
                        reply.Text = SwaetPromiseGate.Apology(asksLocalMapStyle);
                    }

                    reply.Text = SwaetRequest.Soften(reply.Text);
                }
                else if (!searched && !infoUsed && reply != null && !string.IsNullOrWhiteSpace(reply.Text)
                         && SwaetPromiseGate.Find(reply.Text) is { } stall)
                {
                    SwaetLog.Log($"[诚实] 她没真的在后台查，却说了「{stall}」→ 让她自己如实说能力边界");

                    try
                    {
                        var honestAgain = await client.AskAsync(
                                systemThis + "\n\n" + SwaetPromiseGate.HonestHint(asksLocalMapStyle),
                                history, user, token, chatTemperature, picture,
                                origin: "聊天·假进度重说", maxTokens: Math.Max(chatMaxTokens, 240), thinking: chatThinking)
                            .ConfigureAwait(false);

                        if (honestAgain != null && !string.IsNullOrWhiteSpace(honestAgain.Text))
                            reply = honestAgain;
                        else
                            reply.Text = SwaetPromiseGate.Honest(asksLocalMapStyle);
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[诚实] 假进度重说失败（用兜底）");
                        reply.Text = SwaetPromiseGate.Honest(asksLocalMapStyle);
                    }

                    reply.Text = SwaetRequest.Soften(reply.Text);
                }

                // 先用代码做掉一部分"答应过的事"：去掉括号动作 / 换掉骂人词。
                // （这一步必须在检查之前 —— 否则会为了一个括号动作再花一次接口。）
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
                    reply.Text = SwaetRequest.Soften(reply.Text);

                // ★ 2026-11-14 真机：她照着 `[[info: 谱面 6星 4K]]` 报 6.36 / 6.20 / 6.45 和 Jack，
                //   数字 / 键型闸门却当成"数据里没有"打回 —— 因为工具结果没进允许集合。
                //   把这一轮真实查到的资料也交给她（重说时能看到），否则她会把刚查到的真数丢掉。
                string systemForChecks = systemThis;
                var gateStaleNames = staleNames;

                if (agentTurn != null && agentTurn.Evidence.Length > 0)
                {
                    systemForChecks += "\n\n【你这一轮自己查到的资料（回答只能依据这些；和上面冲突时以这份为准）】\n"
                                       + agentTurn.Evidence;
                    SwaetLog.Log($"[工具] 把 {agentTurn.Evidence.Length} 字工具结果算进闸门允许集合");

                    // ★ 2026-11-14 真机：谱面列表里的难度名（如 Jack）是她刚查到的，
                    //   不能因为旧回答里出现过就当成"别的图的名字"打回。允许集合要带上工具结果重算。
                    gateStaleNames = SwaetStaleNameGate.StaleWords(
                        history.Where(m => !m.IsUser).Select(m => m.Content), systemForChecks + "\n" + user);
                }

                // ★ 用户 2026-10-24 第 1/2/3 条：「人味」闸门 ——
                //   先看她有没有**重复自己**、有没有**违反刚答应的要求**、**是不是太啰嗦**。
                //   只提醒一次；她坚持那样说就随她（卡死在闸门上比说错话更不像人）。
                if (!dryRun && reply != null && !string.IsNullOrWhiteSpace(reply.Text))
                {
                    string? issue = SwaetContinuity.Check(reply.Text, memory);
                    string? reminder = issue != null ? SwaetContinuity.ReminderBlock(issue) : null;

                    if (reminder == null && !casualChat)
                    {
                        // ★ 真机 17:18：她把自己的主动评论说成"我说你别硬撑，你没接话"。
                        //   "你说过 / 我说过"必须有原话可对；对不上就重说。
                        //   ⚠️ 2026-11-21：闲聊不再为这句重说（只保留日志里的连续性 / 长度 / 数字闸门）。
                        string? claim = SwaetContext.ClaimIssue(reply.Text, memory, text);

                        if (claim != null)
                        {
                            issue = claim;
                            reminder = SwaetContext.ClaimReminderBlock(claim);
                        }
                    }

                    if (reminder == null)
                    {
                        string? vio = SwaetRequest.Violation(reply.Text, text) ?? SwaetRules.Violation(reply.Text);

                        if (vio != null)
                        {
                            issue = vio;
                            reminder = SwaetRequest.ReminderBlock(vio);
                        }
                    }

                    // ★ 用户 2026-10-24（上下文）：同一件关心的事她已经问过两遍了（饭吃了没 / 睡了没），
                    //   他既没接也没让她再问 → 这一句别再念叨。评论那条路是直接闭嘴（见 Comment）。
                    //   ⚠️ 2026-11-21：闲聊不再为这句重说；真要收住，靠上下文里的「他刚回过」和语气提示。
                    if (reminder == null && !casualChat)
                    {
                        string? repeat = SwaetContext.RepeatIssue(reply.Text, memory, text);

                        if (repeat != null)
                        {
                            issue = repeat;
                            reminder = SwaetContext.ReminderBlock(repeat);
                        }
                    }

                    if (reminder == null)
                    {
                        string? tooLong = SwaetLength.Check(reply.Text, infoScore);

                        if (tooLong != null)
                        {
                            issue = tooLong;
                            reminder = SwaetLength.ReminderBlock(tooLong, infoScore);
                        }
                    }

                    // ★ 2026-11-14：用户反复说「说话人味少」——先抓最明显的客服/总结腔。
                    //   不是内容错，是「建议你 / 我理解 / 总的来说 / 注意休息」这种模板话。
                    if (reminder == null)
                    {
                        string? tone = SwaetVoiceGate.AssistantTone(reply.Text);

                        if (tone != null)
                        {
                            issue = "客服腔：" + tone;
                            reminder = SwaetVoiceGate.HumanizeReminder;
                        }
                    }

                    if (reminder != null)
                    {
                        SwaetLog.Log($"[人味] 这句要重说：{issue}");

                        var again = await client.AskAsync(systemForChecks + "\n\n" + reminder, history, user, token,
                                                          chatTemperature, picture, origin: "聊天·人味重说",
                                                          maxTokens: chatMaxTokens, thinking: chatThinking)
                            .ConfigureAwait(false);

                        if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                            reply = again;
                    }
                }

                // ★ 数字闸门：问数据时她更容易「顺着话头编数字」，这条对聊天尤其重要
                // ★ 闸门：数字 + 键型术语 + 档位名 + 「他没问数据却念数据」。
                //   最后一个只对聊天有意义，所以把**主人原话**（没被包装过的 text）传进去。
                reply = await enforceNumberGate(client, systemForChecks, history, user, token, chatTemperature, picture,
                                                reply, text, currentMapName, mapReport, gateStaleNames, candidates, null,
                                                searched, origin: "聊天", maxTokens: chatMaxTokens, thinking: chatThinking)
                    .ConfigureAwait(false);

                // ★ 2026-11-07 真机截图：她把 `【分段数据…】第1段…rework…` 整段念了出来。
                //   那是给模型看的上下文，不是台词；模型偶尔会照抄，代码兜底以前也会直接返回。
                //   这里最后再拦一次：带内部表头 / 分段表行的回复直接清掉，走下面的短回答。
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text)
                    && SwaetLeakGate.Find(reply.Text) is { } leak)
                {
                    reply.Text = SwaetLeakGate.Clean(reply.Text);

                    SwaetLog.Log($"[闸门] 回复里带了内部数据（{leak}）→ 已清掉"
                                 + (string.IsNullOrWhiteSpace(reply.Text) ? "，改走代码回答" : ""));
                }

                // ★ 2026-11-20：他直接问「网址 / 链接」时，用刚才真实查到的网页回答，
                //   别再让她说「我这边没存下来 / 没法在后台一直弄」。
                // ★ 2026-11-21：先把链接交给她、让她用自己的话回；接口失败才直接贴。
                if (reply != null && SwaetWeb.IsLinkRequest(text)
                    && !reply.Text.Contains("http", StringComparison.OrdinalIgnoreCase)
                    && SwaetWeb.BuildLinksNote(3) is { Length: > 0 } links)
                {
                    SwaetLog.Log("[搜索] 他要链接 → 带着刚查到的网页让她重说");

                    try
                    {
                        var linkAgain = await client.AskAsync(
                                systemThis + "\n\n" + SwaetWeb.LinkRetryHint(links),
                                history, user, token, chatTemperature, picture,
                                origin: "聊天·链接重说", maxTokens: Math.Max(chatMaxTokens, 260), thinking: chatThinking)
                            .ConfigureAwait(false);

                        if (linkAgain != null && !string.IsNullOrWhiteSpace(linkAgain.Text))
                            reply = linkAgain;
                        else
                            reply.Text = "刚才查到的：\n" + links;
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[搜索] 链接重说失败（直接贴链接）");
                        reply.Text = "刚才查到的：\n" + links;
                    }

                    reply.Text = SwaetRequest.Soften(reply.Text);
                }

                // ★ 2026-11-07：她连续说「账号摸不着 / 只读得到屏幕」时，别让她继续错下去。
                // ★ 2026-11-21（用户：「不要触发定式回答」「任何时候都要结合记忆」）：
                //   以前这里直接把代码拼的「你 pp 11,014。」甩出去，像查表，也不带她的语气和刚才的话。
                //   现在先带着账号数据和记忆让她**自己重说一句**；只有接口失败才用代码兜底。
                if (asksProfile && friendMatch == null && playerName == null && reply != null
                    && SwaetProfileAnswer.ShouldReplace(reply.Text, text, memory?.Profile)
                    && SwaetProfileAnswer.Build(memory?.Profile, text) is { Length: > 0 } directProfile)
                {
                    SwaetLog.Log("[账号] 她在拒答 / 打岔 → 带着画像让她重说（不再甩代码答案）");

                    try
                    {
                        var profileAgain = await client.AskAsync(
                                systemThis + "\n\n" + SwaetProfileAnswer.RetryHint(memory?.Profile, text),
                                history, user, token, chatTemperature, picture,
                                origin: "聊天·账号重说", maxTokens: chatMaxTokens, thinking: chatThinking)
                            .ConfigureAwait(false);

                        if (profileAgain != null && !string.IsNullOrWhiteSpace(profileAgain.Text))
                        {
                            reply = profileAgain;
                            reply.Text = SwaetRequest.Soften(reply.Text);
                        }
                        else
                        {
                            reply.Text = directProfile;
                        }
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[账号] 重说失败（用本地画像兜底）");
                        reply.Text = directProfile;
                    }
                }

                // ★ 最后再过一遍：数字闸门的"重说"可能又把括号动作 / 长篇带回来。
                //   短回复（信息量 0~1）**确定性地**收成一句话 —— 不靠模型自觉。
                if (reply != null && !string.IsNullOrWhiteSpace(reply.Text))
                {
                    reply.Text = SwaetRequest.Soften(reply.Text);

                    if (infoScore <= 1 && !continuePrevious)
                        reply.Text = SwaetLength.FitShort(reply.Text, lengthMax, infoScore <= 0 ? 1.5 : 1.6);

                    reply.Text = SwaetSpeech.Naturalize(reply.Text);

                    if (SwaetVoiceGate.Find(reply.Text) is { } voice)
                    {
                        reply.Text = SwaetVoiceGate.Clean(reply.Text);
                        SwaetLog.Log($"[说话] 去掉自我解释 / 助手腔（{voice}）");
                    }

                    reply.Text = SwaetBehavior.ApplyToReply(reply.Text);

                    // 他发得短，就别回一段小作文；数据 / 请求不受这条限制。
                    if (dialogueState.MirrorMax > 0 && !continuePrevious)
                        reply.Text = SwaetLength.FitShort(reply.Text, dialogueState.MirrorMax, 1.5);
                }

                // ★ 2026-11-20：空回答先重试一次，别直接一句「走神了」把话题打断。
                if (!dryRun && (reply == null || string.IsNullOrWhiteSpace(reply.Text)))
                {
                    try
                    {
                        var again = await client.AskAsync(
                            systemThis + "\n\n（你上一条没生成出内容。这次直接说一句完整的话，别空着，也别道歉。）",
                            history, user, token, chatTemperature, picture,
                            origin: "聊天·空回答重试", maxTokens: 300, thinking: false).ConfigureAwait(false);

                        if (again != null && !string.IsNullOrWhiteSpace(again.Text))
                        {
                            reply = again;
                            SwaetLog.Log("[聊天] 空回答 → 重试拿到了一句完整的话");
                        }
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[聊天] 空回答重试失败");
                    }
                }

                if (reply == null || string.IsNullOrWhiteSpace(reply.Text))
                {
                    // 打图时把「当前打到第几秒」交给兜底，才能答「刚刚那段 / 现在这段」。
                    var gameplayWatcher = SwaetPlugin.Instance.Watcher;
                    double? gameplayNowMs = gameplayWatcher?.InGameplay == true
                        ? gameplayWatcher.LivePlaySeconds * 1000.0
                        : null;

                    // 他问账号 → 直接用本地画像兜底；推荐 → 点名候选；其余走谱面数据/判断题。
                    honestAnswer = (friendMatch != null || playerName != null) && friendBlock.Length > 0
                        ? friendBlock
                        : asksProfile
                            ? SwaetProfileAnswer.Build(memory?.Profile, text)
                            : wantRecommend
                            ? (MapLibrary.AnswerRecommendation(candidates, libraryReadable, mapRequest)
                               ?? MapDifficulty.AnswerDataQuestion(mapReport, currentMapName, text, levelSelf, gameplayNowMs))
                            : MapDifficulty.AnswerDataQuestion(mapReport, currentMapName, text, levelSelf, gameplayNowMs);

                    if (!string.IsNullOrWhiteSpace(honestAnswer))
                    {
                        honestAnswer = SwaetLeakGate.Clean(honestAnswer);
                        honestAnswer = SwaetBehavior.ApplyToReply(honestAnswer);

                        if (string.IsNullOrWhiteSpace(honestAnswer))
                            honestAnswer = null;
                    }
                }

                post(() =>
                {
                    Busy = false;

                    // 撤回 / 新一句已经把这一轮顶掉了：旧回答不许再写回记忆和侧边栏。
                    if (generation != chatGeneration)
                    {
                        SwaetLog.Log("[聊天] 这一轮已经被撤回或新消息取代，丢弃旧回答");
                        return;
                    }

                    if (reply == null || string.IsNullOrWhiteSpace(reply.Text))
                    {
                        if (honestAnswer != null)
                        {
                            if (dryRun)
                            {
                                SwaetLog.Log($"[自检] 她的回答（模型那条被闸门拦下，这段是代码如实答的）：{honestAnswer}");
                                return;
                            }

                            string honest = SwaetSpeech.Naturalize(honestAnswer);

                            // 代码报的数：照说、照记（记忆卫生那边会把含数据的旧回答挡在请求之外）
                            bool spoken = overlay.Say(honest);

                            if (spoken && config.ChatVoice)
                                overlay.Tts?.Speak(honest);

                            SwaetLog.Log($"她说（数据由代码如实报，模型那条被她自己编掉了）：{honest}");
                            memory?.AddSwaet(honest);
                            return;
                        }

                        if (dryRun)
                        {
                            SwaetLog.Log("[自检] 她的回答：空（模型没给出可用回答，兜底台词也不适用）");
                            return;
                        }

                        overlay.Say("唔……刚才走神了，你再说一次？");
                        memory?.AddSwaet("唔……刚才走神了，你再说一次？");
                        return;
                    }

                    if (dryRun)
                    {
                        // 自测：**只写日志** —— 不弹气泡、不念语音、不写记忆（不打扰玩家、也不污染她的记忆）
                        SwaetLog.Log($"[自检] 她的回答（未经过滤的模型原始回答）：{reply.Text}");
                        return;
                    }

                    var chatReview = SwaetCritic.Review(reply.Text);

                    if (chatReview.Changed)
                        reply.Text = chatReview.Text;

                    // ★ 2026-12-05：和打图评论同一条顺序 —— 先定情绪，再合成。
                    string? chatEmotion = showEmotionFor(reply, overlay);

                    bool chatSpoken = overlay.Say(reply.Text);

                    if (chatSpoken && config.ChatVoice)
                        overlay.Tts?.Speak(reply.Text, chatEmotion);

                    SwaetLog.Log($"她说：{reply.Text}");

                    if (chatReview.MemoryWorthy)
                        memory?.AddSwaet(reply.Text);
                    else
                        SwaetLog.Log($"[评审] 这句不进记忆：{chatReview.Issue}");

                    if (!string.IsNullOrEmpty(reply.Remember))
                        memory?.Remember(reply.Remember!);

                    applyFavor(reply.FavorDelta);

                    SwaetPlugin.Instance.SaveConfigQuietly();
                });
            }, token);
        }

        /// <summary>
        /// 把「读本地资料」切回更新线程做（当前图 / 侧边栏音乐库都不是线程安全的）。
        /// 1.5 秒没回来就当作没查到，绝不卡住整轮聊天。
        /// </summary>
        private static async Task<string> readInfoAsync(SwaetMemory? memory, string query, CancellationToken token,
                                                        bool toolMode = false)
        {
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                SwaetPlugin.Instance.Post(() =>
                {
                    try
                    {
                        // 工具循环里只给她**真查到的数据**：不重复塞实时感官，也不带"你可以查这些"的菜单。
                        tcs.TrySetResult(SwaetInfo.Build(memory, query, includeSenses: !toolMode, includeHelp: !toolMode));
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[资料] 读本地资料失败");
                        tcs.TrySetResult("");
                    }
                });
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[资料] 切回更新线程失败");
                return "";
            }

            var done = await Task.WhenAny(tcs.Task, Task.Delay(1500, token)).ConfigureAwait(false);

            if (done != tcs.Task)
            {
                SwaetLog.Warn("[资料] 本地资料读取超时（这一轮先不等了）");
                return "";
            }

            return await tcs.Task.ConfigureAwait(false);
        }

        private static string DescribeEvent(string type) => type switch
        {
            "start" => "开局",
            "finish" => "打完",
            "combo" => "连击里程碑",
            "break" => "断连",
            "miss" => "miss",
            "accdrop" => "准度下滑",
            "lowhp" => "血量告急",
            _ => "游戏中"
        };
    }
}
