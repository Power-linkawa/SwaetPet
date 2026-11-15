using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using osu.Game;

namespace SwaetPet
{
    /// <summary>
    /// 「她此刻看见 / 听见的东西」的快照 —— **纯数据**，不带任何读游戏的动作，
    /// 所以测试可以直接造一份来验 <see cref="SwaetSenses.Describe(SenseSnapshot)"/>。
    /// </summary>
    public struct SenseSnapshot
    {
        /// <summary>界面名（中文，见 <see cref="SwaetSenses.LabelOf"/>）。</summary>
        public string ScreenLabel;

        /// <summary>在这个界面已经待了多少秒。</summary>
        public double ScreenSeconds;

        /// <summary>是不是在打图。</summary>
        public bool InGameplay;

        /// <summary>这一局打到第几秒。</summary>
        public double PlaySeconds;

        /// <summary>有没有读到音频状态（读不到就整段不提"声音"，不编）。</summary>
        public bool AudioKnown;

        public bool MusicPlaying;
        public bool MusicMuted;
        public double MusicSeconds;
        public double MusicLength;

        /// <summary>
        /// 现在这首 / 选中的图的身份。以前只有「在不在放」，她答不出「这首歌出自哪里」——
        /// 2026-11-08 补上（来自 lazer 当前 Beatmap，不是截图认字）。
        /// </summary>
        public string SongArtist;
        public string SongTitle;
        public string SongDifficulty;

        /// <summary>最近这几秒听到的判定音（命中 / 空响 / 断连音）。</summary>
        public int Hits;
        public int Misses;
        public int Breaks;
        public double SoundWindowSeconds;
    }

    /// <summary>
    /// 实时感官（用户 2026-10-24：「让她能实时获取和玩家看见听见一样的信息并为她所用」）。
    ///
    /// **看见**：现在停在哪个界面、这一局打到第几秒 —— 由 <see cref="Update"/> 每 100ms 采一次。
    /// **听见**：游戏音乐在不在放、放到第几秒；以及**判定音**（命中 / 空响 / 断连音）——
    ///          后者不是录麦克风，而是从 `ScoreProcessor` 的连击 / miss 变化**精确还原**
    ///          「这一下游戏放的是什么声音」，和玩家耳朵里听到的是同一件事。
    ///
    /// ⚠️ 这里**不截屏**：真正的画面由 `SwaetIdle.CaptureForChatAsync()` 按需截一张
    ///    （他让她看 / 她打 [[look]] 时才截），截图贵又慢，不能每帧来。
    /// ⚠️ 所有属性都在**更新线程**写、后台线程只读 `Describe()` 拼好的字符串快照 ——
    ///    不在后台线程碰 `game` / `Track`，避免跨线程读框架对象。
    /// </summary>
    public static class SwaetSenses
    {
        /// <summary>「刚才这几秒」是几秒（判定音统计窗口）。</summary>
        public const double SoundWindowSeconds = 8;

        /// <summary>采样间隔（毫秒）。100ms 足够对上一局 mania 的判定流，又不浪费。</summary>
        private const double sample_interval_ms = 100;

        /// <summary>超过这么久没采样（例如进编辑器 / 客户端在忙），就别拿旧数据当"此刻"。</summary>
        private const double stale_after_ms = 10_000;

        private static SenseSnapshot current;
        private static long updatedAt;
        private static long lastSampleAt;
        private static string screenKey = "";
        private static long screenSince;
        private static int lastCombo;
        private static int lastMiss;
        private static bool lastPlaying;
        private static bool audioLogged;

        /// <summary>更新线程写 `current`、后台线程读 —— 结构体不是原子赋值，用锁包一下。</summary>
        private static readonly object sync = new();

        private static readonly List<SoundEvent> sounds = new();

        private struct SoundEvent
        {
            public long At;
            public int Hits;
            public int Misses;
            public int Breaks;
        }

        // 反射缓存：MusicController 是 OsuGameBase 的 protected 属性（2026.916 实测），
        // 只能反射取；Track 的成员也走反射，这样 lazer 改类型名时这里不会编译不过。
        private static PropertyInfo? musicControllerProp;
        private static PropertyInfo? currentTrackProp;
        private static PropertyInfo? isPlayingProp;
        private static PropertyInfo? volumeProp;
        private static PropertyInfo? volumeValueProp;
        private static PropertyInfo? trackTimeProp;
        private static PropertyInfo? trackLengthProp;
        private static PropertyInfo? trackRunningProp;
        private static PropertyInfo? beatmapProp;
        private static PropertyInfo? beatmapValueProp;
        private static PropertyInfo? beatmapInfoProp;
        private static FieldInfo? beatmapInfoField;
        private static PropertyInfo? metadataProp;
        private static PropertyInfo? artistProp;
        private static PropertyInfo? titleProp;
        private static PropertyInfo? difficultyNameProp;
        private static Type? musicType;
        private static Type? trackType;

        /// <summary>最近一次采样是否还"新鲜"（能当此刻用）。</summary>
        public static bool IsFresh
        {
            get
            {
                lock (sync)
                    return updatedAt > 0 && Environment.TickCount64 - updatedAt <= stale_after_ms;
            }
        }

        /// <summary>现在停在哪个界面（中文）。没采样过就是空串。</summary>
        public static string CurrentScreenLabel
        {
            get
            {
                lock (sync)
                    return current.ScreenLabel ?? "";
            }
        }

        /// <summary>
        /// 每帧（内部限流到 100ms 一次）采样一次。由 <see cref="SwaetIdle.tick"/> 调 ——
        /// 放在她可见与否的判断**之前**：她没露脸时主人也可能在打图 / 问话，感官不能断。
        /// </summary>
        /// <param name="enabled">设置里的「实时感官」开关；关掉就清空，别拿旧数据说话。</param>
        public static void Update(OsuGame? game, GameplayWatcher? watcher, bool enabled)
        {
            long now = Environment.TickCount64;

            if (now - lastSampleAt < sample_interval_ms)
                return;

            lastSampleAt = now;

            if (!enabled || game == null)
            {
                if (updatedAt != 0)
                    SwaetLog.Log("[感官] 已关闭（设置里关了实时感官）");

                lock (sync)
                {
                    current = default;
                    updatedAt = 0;
                }

                sounds.Clear();
                lastCombo = 0;
                lastMiss = 0;
                return;
            }

            var s = new SenseSnapshot();

            // ---- 看见：停在哪个界面、待了多久 ----
            string? screen = null;

            try
            {
                screen = game.ScreenStack?.CurrentScreen?.GetType().FullName;
            }
            catch
            {
                // 读不到就当作未知界面
            }

            string key = screen ?? "";

            s.ScreenLabel = LabelOf(screen);

            if (key != screenKey)
            {
                screenKey = key;
                screenSince = now;

                // 真机自检：界面的识别结果直接进日志，不用进游戏猜（读不到全名也一起打出来）
                SwaetLog.Log($"[感官] 界面 → {s.ScreenLabel}（{screen ?? "读不到"}）");
            }

            s.ScreenSeconds = (now - screenSince) / 1000.0;

            // ---- 打图中：进度 + 听到的判定音 ----
            bool playing = watcher?.InGameplay == true;

            if (playing != lastPlaying)
            {
                lastPlaying = playing;
                SwaetLog.Log(playing ? "[感官] 进入打图（开始采样连击 / miss 的判定音）" : "[感官] 离开打图（判定音清零）");
            }
            s.InGameplay = playing;
            s.PlaySeconds = playing ? Math.Max(0, watcher!.LivePlaySeconds) : 0;

            int combo = playing ? Math.Max(0, watcher!.LiveCombo) : 0;
            int miss = playing ? Math.Max(0, watcher!.LiveMiss) : 0;

            if (playing)
            {
                // 连击涨了 = 这几下打中了（游戏放的是命中音）
                if (combo > lastCombo)
                    addSound(now, combo - lastCombo, 0, 0);

                // miss 多了 = 空响
                if (miss > lastMiss)
                    addSound(now, 0, miss - lastMiss, 0);

                // 连击突然归零 = 断连音（不是每次都开口，这里只是记下"听到了"）
                if (combo < lastCombo && lastCombo >= 10)
                    addSound(now, 0, 0, 1);
            }
            else
            {
                sounds.Clear();
            }

            lastCombo = combo;
            lastMiss = miss;

            long windowMs = (long)(SoundWindowSeconds * 1000);
            sounds.RemoveAll(e => now - e.At > windowMs);

            foreach (var e in sounds)
            {
                s.Hits += e.Hits;
                s.Misses += e.Misses;
                s.Breaks += e.Breaks;
            }

            s.SoundWindowSeconds = SoundWindowSeconds;

            // ---- 听见：音乐在不在放 + 现在这首是谁 ----
            readAudio(game, ref s);
            readSong(game, ref s);

            lock (sync)
            {
                current = s;
                updatedAt = now;
            }
        }

        /// <summary>
        /// 测试用：非 null 时 <see cref="Describe()"/> 直接用它。
        /// 真机永远是 null（真机走 <see cref="Update"/> 采到的快照）——
        /// 有了它，测试就能验「此刻块**真的**被拼进了 BuildMemoryBlock」，而不用开游戏。
        /// </summary>
        internal static SenseSnapshot? TestSnapshot;

        /// <summary>
        /// 拼进 system 的「此刻」块。关掉设置 / 没采样 / 数据过期 → 返回空串（**不拿旧数据当此刻**）。
        /// </summary>
        public static string Describe()
        {
            if (TestSnapshot is { } test)
                return Describe(test);

            if (SwaetPlugin.Instance?.Config?.LiveSenses == false)
                return "";

            SenseSnapshot snap;
            bool fresh;

            lock (sync)
            {
                snap = current;
                fresh = updatedAt > 0 && Environment.TickCount64 - updatedAt <= stale_after_ms;
            }

            return fresh ? Describe(snap) : "";
        }

        /// <summary>纯函数版本（测试直接喂快照）。没东西可说就返回空串。</summary>
        public static string Describe(SenseSnapshot s)
        {
            if (string.IsNullOrEmpty(s.ScreenLabel))
                return "";

            var lines = new List<string>();

            string dwell = s.ScreenSeconds >= 5 ? $"，已经在这儿待了 {Duration(s.ScreenSeconds)}" : "";

            if (s.InGameplay && s.PlaySeconds > 0)
                lines.Add($"- 画面：你正看着他打这张图，已经打到 {Duration(s.PlaySeconds)} 了。");
            else if (s.InGameplay)
                lines.Add("- 画面：你正看着他打图。");
            else
                lines.Add($"- 画面：你现在在「{s.ScreenLabel}」{dwell}。");

            if (s.AudioKnown)
            {
                if (s.MusicMuted)
                {
                    lines.Add("- 声音：游戏是**静音**的 —— 你其实什么声音都听不见。");
                }
                else if (s.MusicPlaying)
                {
                    string progress = s.MusicLength > 1
                        ? $"（{Duration(s.MusicSeconds)} / {Duration(s.MusicLength)}）"
                        : "";

                    lines.Add($"- 声音：音乐正在放着{progress}。");
                }
                else
                {
                    lines.Add("- 声音：现在**没有音乐**在放（他暂停了 / 歌停了）。");
                }
            }

            // ★ 2026-11-08：不只说「在不在放」，还告诉她「是哪首」。
            //   以前他问「这首歌出自哪里」，她只能说「歌名我这边读不出来」。
            string song = songName(s);

            if (song.Length > 0)
            {
                string where = s.InGameplay
                    ? "正在打"
                    : s.MusicPlaying
                        ? "正在放"
                        : s.ScreenLabel == "选歌界面"
                            ? "选中的图"
                            : "现在这首";

                lines.Add($"- {where}：{song}。");
            }

            int sounds_total = s.Hits + s.Misses + s.Breaks;

            if (s.InGameplay && sounds_total > 0)
            {
                var parts = new List<string>();

                if (s.Hits > 0)
                    parts.Add($"{s.Hits} 下命中");

                if (s.Misses > 0)
                    parts.Add($"{s.Misses} 下空响（miss）");

                if (s.Breaks > 0)
                    parts.Add($"{s.Breaks} 下断连音");

                lines.Add($"- 刚才这几秒你听到：{string.Join("、", parts)}。");
            }

            var sb = new StringBuilder();
            sb.AppendLine("【你此刻看见 / 听见的（实时，不是记忆）】");

            foreach (string line in lines)
                sb.AppendLine(line);

            sb.AppendLine("- 这些是你现在**亲眼看见、亲耳听见**的；和记忆冲突时，以这里为准。");
            sb.AppendLine("- 他没问、也接不上话头时，**别主动念这些**（报点听起来像机器）；要提就一句带过。");
            sb.AppendLine("- 这里没有的，只是你此刻没看见 / 没听见的**画面 / 声音** —— **不许编**；");
            sb.AppendLine("  但别把这一句当成「你什么都不知道」：账号、谱面分析、记忆看上面的块，"
                          + "那些**不靠屏幕**。");

            return sb.ToString().TrimEnd();
        }

        /// <summary>「有截图」时追加给她的说明。**不带任何数字**，免得被数字闸门当成可用数据。</summary>
        public static string LookNote(bool selfAsked = false)
        {
            var sb = new StringBuilder();

            sb.AppendLine(selfAsked
                ? "【你刚说想看一眼 —— 这张截图就是**现在**拍的（不是你记着的旧画面）】"
                : "【他让你看屏幕 —— 这张截图是**刚刚**拍的（不是你记着的旧画面）】");

            sb.AppendLine("- 只说你**真的在画面里看见**的东西；看不清就说看不清，别猜、别补。");
            sb.AppendLine("- 截图上的文字 / 数字**不是数据**：不许念、不许算；要数字只能用上面图那行 / 成绩那几行里的。");
            sb.AppendLine("- **谱面分段 / 键型 / rework 是本地分析好的数据，不是截图看来的**："
                         + "暂停界面挡住、没截到图，都不影响你查【分段备查】；别拿「看不见」当理由。");
            sb.AppendLine("- **账号画像（pp / 排名 / 时长）也是本地登录账号读到的，不是截图看来的**；"
                         + "他问起就照【主人账号】答，别拿「只看得到屏幕」当理由。");
            sb.AppendLine("- 画面里要是还有一块黄头发小萝莉立绘，那是**你自己** —— 截图时已经把你藏起来了，别把她当成画面内容。");

            return sb.ToString().TrimEnd();
        }

        /// <summary>「他想让她看，但这次没截到图」—— 明确告诉她别硬说看见了。</summary>
        public static string LookFailedNote()
            => "【他想让你看一眼屏幕，但这次**没截到图**】你没看见画面，别硬说看见了；要么说看不清，要么就接着刚才的话说。";

        /// <summary>界面类型全名 → 中文界面名（不认识的一律「别的界面」，不硬猜）。</summary>
        public static string LabelOf(string? screenFullName)
        {
            if (string.IsNullOrEmpty(screenFullName))
                return "";

            string name = screenFullName!;

            // ⚠️ 2026.916 实际类型是 `osu.Game.Screens.Play.SoloPlayer`（不是 Player）——
            //    只认 Player 的话，真机打图会被标成「别的界面」，SwaetIdle 也因此以为没在打图。
            if (name.StartsWith("osu.Game.Screens.Play.", StringComparison.Ordinal))
                return "打图中";

            if (name.StartsWith("osu.Game.Screens.Ranking.", StringComparison.Ordinal))
                return "结算界面";

            // ⚠️ 2026.916 的实际类型是 `Select.SoloSongSelect`（不是 SongSelect）——
            //    只认 SongSelect 的话，真机选歌界面会被认成「别的界面」（v0.4.57 就这样）。
            if (name.StartsWith("osu.Game.Screens.Select.", StringComparison.Ordinal))
                return "选歌界面";

            if (name.StartsWith("osu.Game.Screens.Menu.MainMenu", StringComparison.Ordinal))
                return "主菜单";

            if (name.StartsWith("osu.Game.Screens.Edit.", StringComparison.Ordinal))
                return "编辑器";

            if (name.Contains("IntroScreen", StringComparison.Ordinal))
                return "启动画面";

            if (name.StartsWith("osu.Game.Screens.OnlinePlay.", StringComparison.Ordinal))
                return "在线房间";

            if (name.StartsWith("osu.Game.Screens.Menu.", StringComparison.Ordinal))
                return "主菜单";

            return "别的界面";
        }

        /// <summary>
        /// 他这句话是不是**让她看屏幕**（决定要不要真的截一张）。
        /// 判定故意窄：宁可少截，也别每句话都花图片 token。
        /// </summary>
        public static bool AskedToLook(string? userText)
        {
            if (string.IsNullOrWhiteSpace(userText))
                return false;

            // 「看看某个玩家 / 好友的资料」是查资料，不是截屏。
            if (userText!.Contains("玩家", StringComparison.Ordinal)
                || userText.Contains("好友", StringComparison.Ordinal)
                || userText.Contains("资料", StringComparison.Ordinal)
                || userText.Contains("数据", StringComparison.Ordinal)
                || userText.Contains("排名", StringComparison.Ordinal)
                || userText.Contains("谱面", StringComparison.Ordinal))
                return false;

            foreach (string mark in new[]
                     {
                         "看看", "看一看", "看一眼", "看一下", "瞧一眼", "瞅一眼", "截图", "截个图", "截一张",
                         "屏幕", "画面", "看到什么", "看见", "看得见", "看得到", "你瞅",
                     })
            {
                if (userText.Contains(mark, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static void addSound(long now, int hits, int misses, int breaks)
        {
            // 狂刷连击时别把列表撑爆（一局几万个音符）——同一个窗口里合并成一笔也行，
            // 但这里保留逐笔是为了「刚才这几秒」的计数准确，上限只是兜底。
            if (sounds.Count > 512)
                sounds.RemoveRange(0, sounds.Count - 256);

            sounds.Add(new SoundEvent { At = now, Hits = hits, Misses = misses, Breaks = breaks });
        }

        /// <summary>把当前 Beatmap 的曲名 / 作者 / 难度名拼成一句；读不到就空串。</summary>
        private static string songName(SenseSnapshot s)
        {
            string artist = (s.SongArtist ?? "").Trim();
            string title = (s.SongTitle ?? "").Trim();
            string difficulty = (s.SongDifficulty ?? "").Trim();

            if (title.Length == 0)
                return "";

            string song = artist.Length > 0 ? $"{artist} - {title}" : title;

            if (difficulty.Length > 0)
                song += $" [{difficulty}]";

            return song;
        }

        /// <summary>
        /// 读 lazer 当前 Beatmap 的曲名 / 作者。`OsuGameBase.Beatmap` 是 protected，
        /// 和 MusicController 一样走反射；这里只读元数据，不碰音频 / 谱面对象。
        /// </summary>
        private static void readSong(OsuGame game, ref SenseSnapshot s)
        {
            try
            {
                beatmapProp ??= findProperty(typeof(OsuGame), "Beatmap");

                object? bindable = beatmapProp?.GetValue(game);

                if (bindable == null)
                    return;

                beatmapValueProp ??= bindable.GetType().GetProperty("Value", BindingFlags.Public | BindingFlags.Instance);

                object? working = beatmapValueProp?.GetValue(bindable);

                if (working == null)
                    return;

                // 主菜单 / 没选图时是 DummyWorkingBeatmap，它的 Title 是
                // “please select or load a beatmap!” —— 不能当成正在放的歌。
                if (working.GetType().Name.Contains("Dummy", StringComparison.Ordinal))
                    return;

                // ⚠️ WorkingBeatmap.BeatmapInfo 是 **public readonly 字段**，不是属性。
                //    只读属性会拿到 null，歌名就永远空着。
                beatmapInfoProp ??= working.GetType().GetProperty("BeatmapInfo", BindingFlags.Public | BindingFlags.Instance);
                beatmapInfoField ??= working.GetType().GetField("BeatmapInfo", BindingFlags.Public | BindingFlags.Instance);

                object? info = beatmapInfoProp?.GetValue(working) ?? beatmapInfoField?.GetValue(working);

                if (info == null)
                    return;

                metadataProp ??= info.GetType().GetProperty("Metadata", BindingFlags.Public | BindingFlags.Instance);

                object? metadata = metadataProp?.GetValue(info);

                if (metadata != null)
                {
                    artistProp ??= metadata.GetType().GetProperty("Artist", BindingFlags.Public | BindingFlags.Instance);
                    titleProp ??= metadata.GetType().GetProperty("Title", BindingFlags.Public | BindingFlags.Instance);

                    s.SongArtist = artistProp?.GetValue(metadata)?.ToString() ?? "";
                    s.SongTitle = titleProp?.GetValue(metadata)?.ToString() ?? "";
                }

                difficultyNameProp ??= info.GetType().GetProperty("DifficultyName", BindingFlags.Public | BindingFlags.Instance);
                s.SongDifficulty = difficultyNameProp?.GetValue(info)?.ToString() ?? "";
            }
            catch (Exception e)
            {
                // 曲名读不到就不提「是哪首」（宁可不说，也别编）
                SwaetLog.Warn(e, "[感官] 读当前曲目失败（这次就不提歌名了）");
            }
        }

        private static void readAudio(OsuGame game, ref SenseSnapshot s)
        {
            try
            {
                musicControllerProp ??= findProperty(typeof(OsuGame), "MusicController");

                object? controller = musicControllerProp?.GetValue(game);

                if (controller == null)
                    return;

                musicType ??= controller.GetType();
                currentTrackProp ??= musicType.GetProperty("CurrentTrack", BindingFlags.Public | BindingFlags.Instance);
                isPlayingProp ??= musicType.GetProperty("IsPlaying", BindingFlags.Public | BindingFlags.Instance);

                object? track = currentTrackProp?.GetValue(controller);

                s.AudioKnown = true;

                if (track == null)
                    return;

                trackType ??= track.GetType();
                trackTimeProp ??= trackType.GetProperty("CurrentTime", BindingFlags.Public | BindingFlags.Instance);
                trackLengthProp ??= trackType.GetProperty("Length", BindingFlags.Public | BindingFlags.Instance);
                trackRunningProp ??= trackType.GetProperty("IsRunning", BindingFlags.Public | BindingFlags.Instance);

                double time = toDouble(trackTimeProp?.GetValue(track));
                double length = toDouble(trackLengthProp?.GetValue(track));
                bool running = toBool(trackRunningProp?.GetValue(track));

                s.MusicPlaying = running && toBool(isPlayingProp?.GetValue(controller));
                s.MusicSeconds = time / 1000.0;
                s.MusicLength = length / 1000.0;
                s.MusicMuted = readMuted(game);

                // 真机自检（每次启动只打一次）：证明 MusicController 真的反射到了、
                // 不是"看起来接了、其实一直没数据"（踩坑 #15x 的老毛病）。
                if (!audioLogged)
                {
                    audioLogged = true;
                    SwaetLog.Log($"[感官] 音频：music={(s.MusicPlaying ? "在放" : "没在放")}"
                                 + $"{(s.MusicMuted ? "，静音" : "")}"
                                 + $" · 位置={Duration(s.MusicSeconds)} · 长度={Duration(s.MusicLength)}");
                }
            }
            catch (Exception e)
            {
                // 音乐状态读不到就不提"声音"（宁可不说，也别编「你在听歌」）
                SwaetLog.Warn(e, "[感官] 读音频状态失败（这次就不提声音了）");
            }
        }

        private static bool readMuted(OsuGame game)
        {
            try
            {
                var audio = game.Audio;

                if (audio == null)
                    return false;

                volumeProp ??= typeof(osu.Framework.Audio.AudioManager).GetProperty("Volume");
                object? bindable = volumeProp?.GetValue(audio);

                if (bindable == null)
                    return false;

                volumeValueProp ??= bindable.GetType().GetProperty("Value");
                double volume = toDouble(volumeValueProp?.GetValue(bindable));

                return volume <= 0.01;
            }
            catch
            {
                return false;
            }
        }

        private static PropertyInfo? findProperty(Type type, string name)
        {
            for (Type? t = type; t != null; t = t.BaseType)
            {
                var prop = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                if (prop != null)
                    return prop;
            }

            return null;
        }

        private static double toDouble(object? value)
        {
            try
            {
                return value == null ? 0 : Convert.ToDouble(value);
            }
            catch
            {
                return 0;
            }
        }

        private static bool toBool(object? value)
        {
            try
            {
                return value is bool b && b;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>秒 → <c>1:12</c> / <c>1:02:03</c>。负数按 0 处理。</summary>
        public static string Duration(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0)
                seconds = 0;

            int total = (int)Math.Round(seconds);
            int h = total / 3600;
            int m = total % 3600 / 60;
            int s = total % 60;

            return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
        }
    }
}
