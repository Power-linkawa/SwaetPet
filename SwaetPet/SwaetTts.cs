using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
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

        private static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

        private readonly SwaetConfig config;
        private readonly AudioManager? audio;
        private readonly Action<Action> post;

        private Track? currentTrack;
        private ITrackStore? currentStore;
        private CancellationTokenSource? pending;

        public SwaetTts(SwaetConfig config, AudioManager? audio, Action<Action> post)
        {
            this.config = config;
            this.audio = audio;
            this.post = post;
        }

        public bool Ready => config.TtsEnabled && !string.IsNullOrWhiteSpace(config.TtsApiKey) && audio != null;

        /// <summary>让她把这句话念出来（异步，不阻塞游戏）。</summary>
        public void Speak(string text)
        {
            if (!Ready || string.IsNullOrWhiteSpace(text))
                return;

            // 括号里的动作描写不用念出来
            string spoken = DeepSeekClient.CleanForBubble(text);
            if (string.IsNullOrWhiteSpace(spoken))
                return;

            if (spoken.Length > 200)
                spoken = spoken[..200];

            pending?.Cancel();
            pending = new CancellationTokenSource();
            var token = pending.Token;

            Task.Run(async () =>
            {
                byte[]? data = await SynthesizeAsync(spoken, token).ConfigureAwait(false);
                if (data == null || data.Length == 0 || token.IsCancellationRequested)
                    return;

                post(() => play(data));
            }, token);
        }

        private async Task<byte[]?> SynthesizeAsync(string text, CancellationToken token)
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
                        ["format"] = "mp3",
                        ["sample_rate"] = 22050,
                        ["volume"] = (int)Math.Clamp(config.TtsVolume, 0, 100),
                        ["rate"] = Math.Clamp(config.TtsRate, 0.5, 2.0),
                        ["pitch"] = Math.Clamp(config.TtsPitch, 0.5, 2.0),
                    }
                };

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
        private void play(byte[] mp3)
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
                currentTrack.Completed += () =>
                {
                    SwaetLog.Log("语音播放结束");
                    post(stopCurrent);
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
