using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.IO.Stores;

namespace SwaetPet
{
    /// <summary>
    /// 语音播报（阿里云 CosyVoice）。
    /// 接口与参数已实测通过：POST /api/v1/services/audio/tts/SpeechSynthesizer，
    /// 返回 output.audio.url，再下载 mp3 交给 osu.Framework 播放。
    /// </summary>
    public class SwaetTts
    {
        private const string endpoint = "https://dashscope.aliyuncs.com/api/v1/services/audio/tts/SpeechSynthesizer";

        /// <summary>
        /// 合成时向接口要的音量。**不是**播放音量（那是 <see cref="SwaetConfig.TtsVolume"/>）。
        ///
        /// ★ 2026-11-22（用户：「声音有点失真」）：接口的 volume 是「内部归一化之后再乘的增益」，
        ///   实测超过 50 就把波峰直接削平：
        ///     volume 40 → 峰值 -2.3dBFS，削顶 0 个采样点
        ///     volume 55 → 峰值  0.0dBFS，削顶 13~22 个
        ///     volume 70 → 峰值  0.0dBFS，削顶 146 个
        ///     volume 80 → 峰值  0.0dBFS，削顶 660 个（183 段死平的波峰，占 0.85% 采样）
        ///     volume 100 → 削顶 3167 个
        ///   这些平顶就是「发毛 / 失真」的来源，而且后面的暖声低架还会在它上面再削一次。
        ///   所以合成一律要 40 留 3dB 余量，响度交给播放音量 + <see cref="SwaetVoiceFx"/> 的峰值归一。
        /// </summary>
        public const int SynthVolume = 40;

        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

        private readonly SwaetConfig config;
        private readonly AudioManager? audio;
        private readonly Action<Action> post;

        private Track? currentTrack;
        private ITrackStore? currentStore;
        private CancellationTokenSource? pending;

        /// <summary>
        /// 她现在脸上的表情（laugh / angry / sad / shock / shy / sleep / grabbed…）。
        /// 由 <see cref="PetOverlay"/> 在换表情时写进来；合成时换成一句语气指令，让声音跟着脸走。
        /// </summary>
        public string? CurrentEmotion { get; set; }

        /// <summary>一句语音自然播完（不是被下一句打断）时触发，在更新线程上；参数是那一句的正文。</summary>
        public event Action<string>? Finished;

        public SwaetTts(SwaetConfig config, AudioManager? audio, Action<Action> post)
        {
            this.config = config;
            this.audio = audio;
            this.post = post;
        }

        public bool Ready => config.TtsEnabled && !string.IsNullOrWhiteSpace(config.TtsApiKey) && audio != null;

        /// <summary>
        /// 让她把这句话念出来（异步，不阻塞游戏）。
        ///
        /// <paramref name="emotion"/> 是**这一句**的情绪（laugh / angry / sad / shock / shy…）。
        /// 传了就用它；没传才退回 <see cref="CurrentEmotion"/>。
        /// ★ 2026-12-05：表情和语音原来是两条线 —— 回复的 <c>showEmotionFor</c> 在
        ///   <c>Speak</c> 之后才跑，抚摸的 shy 又只停留 1.8 秒，等模型回来早过期了，
        ///   所以 TTS 经常拿不到情绪。现在由调用方把这一句的情绪显式传进来。
        /// </summary>
        public void Speak(string text, string? emotion = null)
        {
            if (!Ready || string.IsNullOrWhiteSpace(text))
                return;

            // 在进后台线程前定住这一句的情绪，避免合成期间被下一句改掉。
            string? voiceEmotion = string.IsNullOrWhiteSpace(emotion) ? CurrentEmotion : emotion;

            // ★ 2026-11-22（用户：「跳过说话中括号的部分，不 tts」+「停顿不合理」）：
            //   原来的 CleanForBubble 只去 [方括号] / 【】，（）里的动作描写会被念出来；
            //   而且「osu!lazer」里的感叹号会被接口当成句末，一句话断成两截（实测 8.5 秒、8 个停顿）。
            //   现在统一走 NormalizeForSpeech：去括号 → 修英文里的标点 → 半角标点转全角。
            string spoken = NormalizeForSpeech(text);
            if (string.IsNullOrWhiteSpace(spoken))
                return;

            if (spoken.Length > 200)
                spoken = spoken[..200];

            // ★ 2026-11-21（用户：「加上气音」）：在正文最前面拼语气标签，例如 [asmr] / [whispers]。
            //   标签只控制合成风格，不会被念出来；插件其它地方（气泡、记忆）用的仍是 clean 后的正文。
            string tag = (config.TtsStyleTag ?? "").Trim();

            if (tag.Length > 0 && !spoken.StartsWith(tag, StringComparison.Ordinal))
                spoken = tag + spoken;

            pending?.Cancel();
            pending = new CancellationTokenSource();
            var token = pending.Token;

            // ★ 2026-11-21（用户：「语音没结束…下一句不出现」）：
            //   新的一句要开口时先停掉上一句。否则上一句能在下一句已经显示之后再响一两秒，
            //   听起来就像「下一句一直不出来」。
            post(stopCurrent);

            // ★ 2026-11-21（用户：「生成可以以逗号为分隔，同时生成语音，以便加快速度」）：
            //   一句长话按逗号切成 2~3 段，并行请求，再把 wav 的 PCM 拼回一条；
            //   总耗时从「三段相加」变成「最慢那一段」。短句 / 只有一句的仍然走原来的一次请求。
            var segments = config.TtsSplitByComma
                ? SplitForSpeech(spoken, Math.Clamp(config.TtsMaxSegments, 1, 4))
                : new List<string> { spoken };

            bool split = segments.Count > 1;

            Task.Run(async () =>
            {
                byte[]? data = null;

                if (split)
                {
                    data = await SynthesizeMergedAsync(segments, token, voiceEmotion).ConfigureAwait(false);

                    // 并行 / 合并失败就退回整句一次（宁可慢，也不能没声音）
                    if (data == null && !token.IsCancellationRequested)
                        data = await SynthesizeAsync(spoken, token, "wav", 24000, voiceEmotion).ConfigureAwait(false);
                }
                else
                {
                    // ★ 2026-11-21（用户：「语调有些尖，且不够柔弱」）：
                    //   mp3 没法在内存里做滤波，统一改要 wav，合成完先过一遍暖声 EQ。
                    data = await SynthesizeAsync(spoken, token, "wav", 24000, voiceEmotion).ConfigureAwait(false);
                }

                if (data == null || data.Length == 0 || token.IsCancellationRequested)
                    return;

                // ★ 2026-11-21（用户：「并行生成语音的间隔不合理」）：
                //   接口每条会带 0.3~0.9s 开头静音 + 0.4~0.5s 结尾静音；直接拼 PCM 的话
                //   每两句之间会空将近一秒。播放前统一把首尾静音剪掉，段与段之间由
                //   MergeWithGap 固定留 150ms。
                data = SwaetVoiceFx.Trim(data);

                if (config.TtsSoften)
                    data = SwaetVoiceFx.Soften(data, config.TtsBreath);
                else
                    data = SwaetVoiceFx.Normalize(data);

                post(() => play(data, spoken));
            }, token);
        }

        /// <summary>
        /// 去掉**不该念出来**的括号内容：（）() 【】[] —— 动作描写、补充说明都不念。
        /// 气泡和记忆里仍然保留原文，只影响 TTS。
        /// </summary>
        public static string CleanForSpeech(string? text)
        {
            string t = text ?? "";

            // 括号可能嵌套（「（他小声说（真的））」），迭代几轮把内层也清掉。
            for (int i = 0; i < 4; i++)
            {
                string next = Regex.Replace(t, @"[（(【\[](?:[^（()）【】\[\]]*)[）)】\]]", "");

                if (next == t)
                    break;

                t = next;
            }

            // 没闭合的左括号：从它到结尾都不要（「（小声」这种半截输出）
            t = Regex.Replace(t, @"[（(【\[](?:[^）)】\]]*)$", "");

            // markdown 的强调符号念出来会变成怪停顿
            t = t.Replace("*", "").Replace("`", "").Replace("#", "");

            return Regex.Replace(t, @"[ \t]{2,}", " ").Trim();
        }

        /// <summary>
        /// 合成前的文本归一化。除了去括号，还修两类会制造「不合理停顿」的东西：
        ///
        ///   1. 英文单词里的标点：「osu!lazer」的 `!` 会被接口当成句末 ——
        ///      同一句话实测整句一次要 8.54 秒、8 个停顿（410/460/410ms），
        ///      把 `osu!` 改成 `osu` 之后是 5.57 秒、3 个停顿（380/330/280ms）。
        ///   2. 半角标点：`,` `?` `;` 在中文里会让模型按英文节奏断，统一换成全角。
        ///
        /// 句末的 `！` / `？` 不动 —— 那是真的语气，不是误判。
        /// </summary>
        public static string NormalizeForSpeech(string? text)
        {
            string t = CleanForSpeech(text);

            if (t.Length == 0)
                return "";

            // ★ 2026-12-05（用户：「抚摸时 TTS 慢得很奇怪」）：
            //   中文省略号会被接口读成一串长停顿；抚摸台词里几乎每句都有「……」，
            //   去括号后经常还是「……你那手法……」，听起来就变成慢吞吞的怪语速。
            //   统一压成逗号（短停顿），句首/句尾的标点在最后再去掉。
            t = Regex.Replace(t, @"…+", "，");
            t = Regex.Replace(t, @"[—–]{2,}", "，");

            // 专有名词 osu! 先单独处理（它是感叹号误判的最大来源）
            // ⚠️ 换成「osu + 空格」而不是「osu」：否则 osu!lazer 会粘成 osulazer。
            t = Regex.Replace(t, @"osu\s*!", "osu ", RegexOptions.IgnoreCase);

            // 夹在字母/数字中间的感叹号：不是句末，是单词的一部分
            t = Regex.Replace(t, @"(?<=[A-Za-z0-9])!(?=[A-Za-z0-9])", " ");

            t = t.Replace(",", "，").Replace(";", "；").Replace(":", "：").Replace("?", "？");

            // 三个以上的点统一成中文省略号（接口读「点点点」会拖长）
            t = Regex.Replace(t, @"\.{3,}", "…");

            // 连续标点 / 多余空白收敛
            t = Regex.Replace(t, @"([，,]){2,}", "，");
            t = Regex.Replace(t, @"[ \t]{2,}", " ");

            // 中文标点旁边不留空格：「你好， 那就走」里的空格会被读成一次停顿
            t = Regex.Replace(t, @"\s*([，。！？；：…])\s*", "$1");

            // 句首/句尾的标点只会变成一次没意义的停顿（「……都这么晚了」开头空半秒）
            t = Regex.Replace(t, @"^[，。！？；：、\s]+", "");
            t = Regex.Replace(t, @"[，、；：]+$", "");

            return t.Trim();
        }

        /// <summary>
        /// 按逗号 / 分号 / 顿号把一句话切成最多 <paramref name="maxParts"/> 段。
        /// 太短（不到 30 字）或没有可切的标点就原样返回一段 —— 切太碎会失去语气连贯。
        /// </summary>
        public static IReadOnlyList<string> SplitForSpeech(string text, int maxParts)
        {
            var single = new List<string> { text };

            if (string.IsNullOrWhiteSpace(text) || maxParts <= 1 || text.Length < 18)
                return single;

            var raw = text
                      .Split(new[] { '，', ',', '；', ';', '、' }, StringSplitOptions.RemoveEmptyEntries)
                      .Select(s => s.Trim())
                      .Where(s => s.Length > 0)
                      .ToList();

            if (raw.Count <= 1)
                return single;

            var parts = new List<string>();

            if (raw.Count <= maxParts)
            {
                parts.AddRange(raw);
            }
            else
            {
                parts.AddRange(raw);

                // 分段太多时，反复把「最短的相邻两段」并起来，直到只剩 maxParts 段。
                // （直接按固定长度分组会并过头，4 段会被并成 2 段。）
                while (parts.Count > maxParts)
                {
                    int bestAt = 0;
                    int bestLen = int.MaxValue;

                    for (int i = 0; i < parts.Count - 1; i++)
                    {
                        int len = parts[i].Length + parts[i + 1].Length;

                        if (len < bestLen)
                        {
                            bestLen = len;
                            bestAt = i;
                        }
                    }

                    parts[bestAt] = parts[bestAt] + parts[bestAt + 1];
                    parts.RemoveAt(bestAt + 1);
                }
            }

            return parts;
        }

        /// <summary>并行合成每个分段（wav），全部成功才合并；任一段失败返回 null 交给整句回退。</summary>
        private async Task<byte[]?> SynthesizeMergedAsync(IReadOnlyList<string> segments, CancellationToken token, string? emotion)
        {
            try
            {
                var tasks = segments.Select(s => SynthesizeAsync(s, token, "wav", 24000, emotion)).ToArray();
                byte[]?[] results = await Task.WhenAll(tasks).ConfigureAwait(false);

                if (results.Any(r => r == null || r.Length == 0))
                    return null;

                // 每段先剪掉首尾静音，再按 150ms 的固定间隔拼 —— 不把两段自带的静音叠在一起。
                var trimmed = results.Select(r => SwaetVoiceFx.Trim(r!)).ToList();

                return SwaetVoiceFx.MergeWithGap(trimmed, 150) ?? MergeWav(trimmed);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 把多段 wav 的 PCM 拼成一条（各段必须同格式）。
        /// 直接按 "data" 块定位 PCM —— 接口返回的 wav 头里长度字段有时是 0x7FFFFFFF，不能信。
        /// </summary>
        public static byte[]? MergeWav(IReadOnlyList<byte[]> parts)
        {
            if (parts == null || parts.Count == 0)
                return null;

            if (parts.Count == 1)
                return parts[0];

            int dataAt = IndexOfAscii(parts[0], "data");

            if (dataAt < 0)
                return null;

            int offset = dataAt + 8;

            foreach (byte[] part in parts)
            {
                if (part.Length <= offset || IndexOfAscii(part, "data") != dataAt)
                    return null;
            }

            int totalPcm = parts.Sum(p => p.Length - offset);
            var merged = new byte[offset + totalPcm];

            Array.Copy(parts[0], 0, merged, 0, offset);

            int pos = offset;

            foreach (byte[] part in parts)
            {
                int len = part.Length - offset;
                Array.Copy(part, offset, merged, pos, len);
                pos += len;
            }

            // 标准 PCM 头：文件长度在 4，data 长度在 40
            if (offset >= 44)
            {
                WriteInt32(merged, 4, merged.Length - 8);
                WriteInt32(merged, 40, totalPcm);
            }

            return merged;
        }

        private static int IndexOfAscii(byte[] data, string ascii)
        {
            byte[] needle = Encoding.ASCII.GetBytes(ascii);

            for (int i = 0; i <= data.Length - needle.Length; i++)
            {
                bool ok = true;

                for (int j = 0; j < needle.Length; j++)
                {
                    if (data[i + j] != needle[j])
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok)
                    return i;
            }

            return -1;
        }

        private static void WriteInt32(byte[] data, int at, int value)
        {
            data[at] = (byte)value;
            data[at + 1] = (byte)(value >> 8);
            data[at + 2] = (byte)(value >> 16);
            data[at + 3] = (byte)(value >> 24);
        }

        private async Task<byte[]?> SynthesizeAsync(string text, CancellationToken token,
                                                   string format = "mp3", int sampleRate = 22050,
                                                   string? emotion = null)
        {
            try
            {
                var payload = new Dictionary<string, object?>
                {
                    ["model"] = config.TtsModel,
                    ["input"] = new Dictionary<string, object?>
                    {
                        ["text"] = text,
                        ["voice"] = config.TtsVoice,
                        ["format"] = format,
                        ["sample_rate"] = sampleRate,
                        ["volume"] = SynthVolume,
                        ["rate"] = Math.Clamp(config.TtsRate, 0.5, 2.0),
                        ["pitch"] = Math.Clamp(config.TtsPitch, 0.5, 2.0),
                    }
                };

                // ★ 2026-11-21（用户：「机械感有点强 / 加入情绪感，跟随表情变化」）：
                //   qwen-audio 系列支持用自然语言指令控制语气。这里按她**当前的表情**拼一句，
                //   比如害羞 → 「小声、有点吞吐，带一点气声」，生气 → 「赌气、语速快一点」。
                //   ⚠️ 只有 qwen-audio 支持这个参数；cosyvoice 收到 parameters 会 400，所以按模型名判断。
                if (config.TtsModel.Contains("qwen-audio", StringComparison.OrdinalIgnoreCase))
                {
                    string instruction = BuildInstruction(config, emotion);

                    // ★ 2026-11-28（用户：「语音强调位置不当」）：
                    //   instruction 会覆盖模型自己按句法算的重音，指令一变，重音就跑到怪地方。
                    //   平时（没有强情绪）**不发 instruction**，让模型用它自己的重音；
                    //   只有笑 / 生气 / 难过这类明确情绪才发一句短的。
                    if (instruction.Length > 0)
                    {
                        payload["parameters"] = new Dictionary<string, object?>
                        {
                            ["instruction"] = instruction,
                        };
                    }
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + config.TtsApiKey.Trim());
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await http.SendAsync(request, token).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    SwaetLog.Warn($"语音接口返回 {(int)response.StatusCode}：{Shorten(body)}");
                    return null;
                }

                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("output", out var output) ||
                    !output.TryGetProperty("audio", out var audioNode) ||
                    !audioNode.TryGetProperty("url", out var urlNode))
                {
                    SwaetLog.Warn("语音接口没有返回音频地址：" + Shorten(body));
                    return null;
                }

                string? url = urlNode.GetString();
                if (string.IsNullOrWhiteSpace(url))
                    return null;

                byte[] data = await http.GetByteArrayAsync(url!, token).ConfigureAwait(false);
                SwaetLog.Log($"语音合成完成：{text.Length} 字 → {data.Length / 1024} KB");
                return data;
            }
            catch (TaskCanceledException)
            {
                return null;
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "语音合成失败");
                return null;
            }
        }

        /// <summary>在更新线程里播放（osu.Framework 的音频需要在这里操作）。</summary>
        private void play(byte[] mp3, string text)
        {
            try
            {
                if (audio == null)
                {
                    SwaetLog.Warn("拿不到 AudioManager，无法播放语音");
                    return;
                }

                stopCurrent();

                currentStore = audio.GetTrackStore(new SingleByteStore(mp3, "swaet_voice"));
                currentTrack = currentStore.Get("swaet_voice");

                if (currentTrack == null)
                {
                    SwaetLog.Warn("音频解码失败（Track 为空）");
                    stopCurrent();
                    return;
                }

                currentTrack.Volume.Value = Math.Clamp(config.TtsVolume / 100.0, 0, 1);

                // ⚠️ 只认「这一条」播完：上一句如果已经被下一句打断，它的 Completed 不能把新的一句停掉。
                Track? finishedTrack = currentTrack;

                currentTrack.Completed += () =>
                {
                    SwaetLog.Log("语音播放结束");
                    post(() =>
                    {
                        if (!ReferenceEquals(currentTrack, finishedTrack))
                            return;

                        Finished?.Invoke(text);
                        stopCurrent();
                    });
                };
                currentTrack.Start();
                SwaetLog.Log($"语音开始播放（音量 {config.TtsVolume}%）");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "播放语音失败");
                stopCurrent();
            }
        }

        private void stopCurrent()
        {
            try
            {
                currentTrack?.Stop();
                currentTrack?.Dispose();
                currentStore?.Dispose();
            }
            catch
            {
                // 忽略
            }
            finally
            {
                currentTrack = null;
                currentStore = null;
            }
        }

        /// <summary>
        /// 把「基础语气（设置里写的）」和「当前表情对应的语气」拼成一句 instruction。
        ///
        /// ★ 2026-11-28（用户：「语调超级奇怪，只有一个调，语速不合理」）：
        ///   实测「用轻声、软一点的语气说，带一点气音」会把模型推进**耳语寄存器**：
        ///   同一句、同 pitch 1.03，音高范围 216~263Hz（只有 47Hz），语速 3.9 字/秒；
        ///   换成「说话轻一点，声音软一点，但别拖」后是 224~382Hz（158Hz）、4.5 字/秒。
        ///   所以默认指令**不许出现「轻声 / 小声 / 气音」**——气声交给本地
        ///   <see cref="SwaetVoiceFx"/>，不要再让模型小声念。
        /// </summary>
        public static string BuildInstruction(SwaetConfig config, string? emotion)
        {
            string baseInst = (config.TtsInstruction ?? "").Trim();
            string emo = emotionInstruction(emotion);

            if (baseInst.Length == 0)
                return emo;

            return emo.Length == 0 ? baseInst : baseInst + " " + emo;
        }

        /// <summary>表情 → 语气指令。改这里就能调她每种情绪的声音。</summary>
        private static string emotionInstruction(string? emotion) => emotion switch
        {
            "laugh" => "用忍不住笑出来的语气说，语速轻快一点。",
            "angry" => "用生气、赌气的语气说，语速快一点。",
            "sad" => "用委屈、难过的语气说，声音低一点，但语速正常，不要拖长音。",
            "shock" => "用被吓到、惊讶的语气说，语速正常，不要拖长。",
            // ★ 2026-12-05（用户：「抚摸时 TTS 慢得很奇怪」）：
            //   原来的「有点吞吐 / 声音软一点」会把模型推进慢速耳语，抚摸一句能拖很久。
            //   害羞只保留语气，语速交回正常；气声由本地 SwaetVoiceFx 负责。
            "shy" => "用害羞、有点别扭的语气说，语速正常，句尾不要拖长。",
            "sleep" => "用困倦、迷迷糊糊的语气说，语速稍慢一点，但不要拖长每个字。",
            "grabbed" => "用被突然抓住、慌张的语气说，语速快一点，不要拖长。",
            _ => "",
        };

        private static string Shorten(string s) => string.IsNullOrEmpty(s) || s.Length <= 200 ? s : s[..200] + "…";

        /// <summary>把内存里的 mp3 包装成 osu.Framework 能读的资源。</summary>
        private sealed class SingleByteStore : IResourceStore<byte[]>
        {
            private readonly byte[] data;
            private readonly string name;

            public SingleByteStore(byte[] data, string name)
            {
                this.data = data;
                this.name = name;
            }

            public byte[]? Get(string requested) => data;

            public Task<byte[]?> GetAsync(string requested, CancellationToken cancellationToken = default)
                => Task.FromResult<byte[]?>(data);

            public Stream? GetStream(string requested) => new MemoryStream(data, false);

            public IEnumerable<string> GetAvailableResources() => new[] { name };

            public void Dispose()
            {
            }
        }
    }
}
