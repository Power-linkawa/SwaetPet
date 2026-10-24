using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework;
using osu.Framework.Audio;
using osu.Framework.Graphics;
using osu.Framework.IO.Stores;
using osu.Framework.Platform;

namespace SwaetTest
{
    /// <summary>
    /// 用真实 mp3 验证「内存字节 → TrackStore → Track → 播放」链路。
    /// 注意：headless host 的 DI 里没有 AudioManager，但 Game.Audio 是 public，可以直接用。
    /// </summary>
    public static class AudioTest
    {
        public static int Run(string mp3Path)
        {
            if (!File.Exists(mp3Path))
            {
                Console.WriteLine("找不到 mp3: " + mp3Path);
                return 1;
            }

            byte[] data = File.ReadAllBytes(mp3Path);
            Console.WriteLine($"测试音频: {mp3Path}（{data.Length / 1024} KB）");

            int result = 1;
            using var host = new HeadlessGameHost("swaet_audio_test", new HostOptions());
            host.Run(new AudioProbeGame(data, r => result = r));
            return result;
        }

        private partial class AudioProbeGame : Game
        {
            private readonly byte[] data;
            private readonly Action<int> report;
            private bool done;

            public AudioProbeGame(byte[] data, Action<int> report)
            {
                this.data = data;
                this.report = report;
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                try
                {
                    AudioManager? audio = Audio;
                    Console.WriteLine($"  [INFO] Game.Audio = {(audio == null ? "null ✗" : "可用 ✓")}");

                    if (audio == null)
                    {
                        report(1);
                        Schedule(Exit);
                        return;
                    }

                    var store = new SingleByteStore(data);
                    var trackStore = audio.GetTrackStore(store);
                    var track = trackStore.Get("voice");

                    if (track == null)
                    {
                        Console.WriteLine("  [FAIL] TrackStore.Get 返回 null（解码失败）");
                        report(1);
                        Schedule(Exit);
                        return;
                    }

                    Console.WriteLine($"  [OK]   建轨成功：长度 = {track.Length:F0} ms");
                    track.Volume.Value = 0.7;
                    track.Start();
                    Console.WriteLine($"  [OK]   已开始播放：IsRunning = {track.IsRunning}");

                    track.Completed += () =>
                    {
                        if (done) return;
                        done = true;
                        Console.WriteLine("  [OK]   播放完成事件已触发");
                        track.Dispose();
                        trackStore.Dispose();
                        report(0);
                        Schedule(Exit);
                    };

                    Scheduler.AddDelayed(() =>
                    {
                        if (done) return;
                        done = true;
                        Console.WriteLine($"  [INFO] 3 秒到，CurrentTime = {track.CurrentTime:F0} ms（无头设备不出声属正常）");
                        track.Stop();
                        track.Dispose();
                        trackStore.Dispose();
                        report(0);
                        Exit();
                    }, 3000);
                }
                catch (Exception e)
                {
                    Console.WriteLine("  [FAIL] 播放链路异常: " + e.GetType().Name + ": " + e.Message);
                    report(1);
                    Schedule(Exit);
                }
            }
        }

        private sealed class SingleByteStore : IResourceStore<byte[]>
        {
            private readonly byte[] data;

            public SingleByteStore(byte[] data) => this.data = data;

            public byte[]? Get(string name) => data;

            public Task<byte[]?> GetAsync(string name, CancellationToken cancellationToken = default)
                => Task.FromResult<byte[]?>(data);

            public Stream? GetStream(string name) => new MemoryStream(data, false);

            public IEnumerable<string> GetAvailableResources() => new[] { "voice" };

            public void Dispose()
            {
            }
        }
    }
}
