using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SwaetPet
{
    /// <summary>一条直播间弹幕。</summary>
    public sealed class LiveDanmu
    {
        public string User = "";
        public string Text = "";
        public long AtMs;
        public string Key = "";
    }

    /// <summary>
    /// 「找到直播软件 + 从它嘴里问出直播间号」。
    ///
    /// 用户 2026-10-23 第 1 条：「如果有直播的评论，隔段时间将直播的评论加入短期记忆」。
    /// 本机装的直播软件是**哔哩哔哩直播姬**（livehime）。它不会把弹幕交给别的程序，
    /// 但它会把自己的 room_id 写进调试日志（`%LOCALAPPDATA%\bililive\User Data\bililive_debug.log`），
    /// 我们从那份日志里捡出房间号，再用 B 站公开的弹幕长连接拿弹幕 —— 不用登录、不用插件。
    /// </summary>
    public static class SwaetLiveDetect
    {
        /// <summary>直播软件进程名 → 显示名（只列真会遇到的）。</summary>
        private static readonly (string proc, string name)[] software =
        {
            ("livehime", "哔哩哔哩直播姬"),
            ("bililive", "哔哩哔哩直播姬"),
            ("obs64", "OBS Studio"),
            ("obs32", "OBS Studio"),
            ("streamlabs", "Streamlabs Desktop"),
            ("douyin", "抖音直播伴侣"),
            ("kuaishou", "快手直播伴侣"),
            ("huya", "虎牙直播"),
            ("douyu", "斗鱼直播伴侣"),
            ("prism", "PRISM Live"),
            ("xsplit", "XSplit"),
        };

        /// <summary>现在开着的直播软件名（没有就返回 null）。</summary>
        public static string? RunningSoftware()
        {
            try
            {
                foreach (var (proc, name) in software)
                {
                    if (Process.GetProcessesByName(proc).Length > 0)
                        return name;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[直播] 枚举进程失败（已忽略）");
            }

            return null;
        }

        /// <summary>装没装直播姬（用来在面板上显示状态）。</summary>
        public static bool LiveHimeInstalled()
        {
            foreach (string p in installDirs)
            {
                try
                {
                    if (Directory.Exists(p))
                        return true;
                }
                catch
                {
                    // ignore
                }
            }

            return logCandidates().Any(File.Exists);
        }

        private static readonly string[] installDirs =
        {
            @"C:\Program Files\livehime",
            @"C:\Program Files (x86)\livehime",
            @"D:\livehime", @"E:\livehime", @"F:\livehime",
        };

        /// <summary>直播姬可能写调试日志的位置（按可能性排序）。</summary>
        public static IEnumerable<string> logCandidates()
        {
            var found = new List<string>();
            string? local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            string? roaming = Environment.GetEnvironmentVariable("APPDATA");

            if (!string.IsNullOrEmpty(local))
                found.Add(Path.Combine(local, "bililive", "User Data", "bililive_debug.log"));

            if (!string.IsNullOrEmpty(roaming))
            {
                found.Add(Path.Combine(roaming, "livehime", "User Data", "bililive_debug.log"));
                found.Add(Path.Combine(roaming, "bilibili", "User Data", "bililive_debug.log"));
            }

            foreach (string root in installDirs)
            {
                try
                {
                    if (!Directory.Exists(root))
                        continue;

                    foreach (string sub in Directory.GetDirectories(root))
                    {
                        found.Add(Path.Combine(sub, "User Data", "bililive_debug.log"));
                        found.Add(Path.Combine(sub, "logs", "bililive_debug.log"));
                    }
                }
                catch
                {
                    // ignore
                }
            }

            return found;
        }

        private static readonly Regex roomIdRegex =
            new(@"room_?id\s*[=:]\s*(\d{4,12})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// 从直播姬日志里捡**最近一次**的房间号（它推流时会把 room_id 打出来）。
        /// 找不到返回 0。第二次返回命中的日志路径（面板上显示用，方便排查）。
        /// </summary>
        public static int FindRoomId(out string logPath)
        {
            logPath = "";

            foreach (string path in logCandidates())
            {
                try
                {
                    if (!File.Exists(path))
                        continue;

                    var info = new FileInfo(path);
                    if (info.Length <= 0)
                        continue;

                    // 只看日志尾巴（日志能到几 MB，没必要整份读）
                    const int tail = 2 * 1024 * 1024;
                    long start = Math.Max(0, info.Length - tail);
                    string blob;

                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        fs.Seek(start, SeekOrigin.Begin);
                        using var reader = new StreamReader(fs, Encoding.UTF8, true);
                        blob = reader.ReadToEnd();
                    }

                    int last = 0;

                    foreach (Match m in roomIdRegex.Matches(blob))
                    {
                        if (int.TryParse(m.Groups[1].Value, out int id) && id > 1000)
                            last = id;
                    }

                    if (last > 0)
                    {
                        logPath = path;
                        return last;
                    }
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, $"[直播] 读直播姬日志失败：{path}");
                }
            }

            return 0;
        }
    }

    /// <summary>
    /// B 站弹幕长连接（不登录也能收）。
    ///
    /// 协议要点：包头 16 字节（大端：总长 / 头长 / 协议版本 / 操作码 / 序号），
    /// op=7 认证、op=2 心跳、op=8 认证回执、op=5 通知（`protover=2` → zlib 压缩，里面还套着若干个包）。
    /// ⚠️ HTTP 的「弹幕历史」接口现在被风控了（返回 code=0 但内容为空），所以只能走长连接。
    /// </summary>
    public sealed class SwaetLiveChat : IDisposable
    {
        private readonly ConcurrentQueue<LiveDanmu> pending = new();
        private readonly CancellationTokenSource cts = new();
        private readonly HttpClient http = new();
        private Task? worker;
        private volatile int roomId;

        public bool Connected { get; private set; }

        public string Status { get; private set; } = "未开始";

        /// <summary>直播间是否在播（-1 未知 / 0 未开播 / 1 在播）。</summary>
        public int LiveStatus { get; private set; } = -1;

        public string Title { get; private set; } = "";

        public int RoomId => roomId;

        /// <summary>已经收到过多少条弹幕（含被去重前的）。</summary>
        public int Received;

        public SwaetLiveChat(int room)
        {
            roomId = room;
            http.Timeout = TimeSpan.FromSeconds(10);
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://live.bilibili.com/");
        }

        public void Start()
        {
            if (worker != null)
                return;

            worker = Task.Run(() => loopAsync(cts.Token));
        }

        /// <summary>换房间（直播姬重开播换了房间号时）。</summary>
        public void SetRoom(int room)
        {
            if (room == roomId)
                return;

            roomId = room;
            SwaetLog.Log($"[直播] 直播间号变了 → {room}，重连");
            dropSocket();
        }

        /// <summary>取走这一轮收到的弹幕。</summary>
        public List<LiveDanmu> Drain()
        {
            var list = new List<LiveDanmu>();

            while (pending.TryDequeue(out var d))
                list.Add(d);

            return list;
        }

        private ClientWebSocket? socket;

        private void dropSocket()
        {
            var s = socket;
            socket = null;
            Connected = false;

            try
            {
                s?.Abort();
                s?.Dispose();
            }
            catch
            {
                // ignore
            }
        }

        private async Task loopAsync(CancellationToken ct)
        {
            int failures = 0;

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (roomId <= 0)
                    {
                        Status = "还没拿到直播间号";
                        await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                        continue;
                    }

                    bool healthy = await sessionAsync(ct).ConfigureAwait(false);
                    failures = healthy ? 0 : failures + 1;
                    Status = healthy ? "连接已断开" : $"连不上（第 {failures} 次）";
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception e)
                {
                    failures++;
                    Status = "出错：" + e.GetType().Name;
                    SwaetLog.Warn(e, "[直播] 弹幕长连接出错（会自动重连）");
                }

                dropSocket();

                int delay = Math.Min(30, 5 * Math.Max(1, failures));

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(delay), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        /// <summary>连一次，直到断开/取消才返回。</summary>
        private async Task<bool> sessionAsync(CancellationToken ct)
        {
            (string token, string host, int port) = await getConfAsync().ConfigureAwait(false);

            if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(host))
            {
                Status = "拿不到弹幕 token（没开播？）";
                await refreshRoomInfoAsync().ConfigureAwait(false);
                return false;
            }

            var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Origin", "https://live.bilibili.com");
            socket = ws;

            await ws.ConnectAsync(new Uri($"wss://{host}:{port}/sub"), ct).ConfigureAwait(false);

            Status = "已连接";
            Connected = true;

            string auth = JsonSerializer.Serialize(new
            {
                uid = 0,
                roomid = roomId,
                protover = 2,
                platform = "web",
                type = 2,
                key = token,
            });

            await ws.SendAsync(new ArraySegment<byte>(pack(7, Encoding.UTF8.GetBytes(auth))),
                WebSocketMessageType.Binary, true, ct).ConfigureAwait(false);

            await refreshRoomInfoAsync().ConfigureAwait(false);
            SwaetLog.Log($"[直播] 已连上弹幕服务器 {host}:{port}（房间 {roomId}）");

            var buffer = new byte[64 * 1024];
            var frame = new MemoryStream();
            DateTime lastHeartbeat = DateTime.UtcNow;
            DateTime lastInfo = DateTime.UtcNow;

            // ⚠️ 心跳 / 状态刷新放进**单独的任务**，接收循环只管收：
            //    以前是在 ReceiveAsync 上挂一个 3 秒的 CancelAfter 来做"超时就回去发心跳"，
            //    结果取消接收会直接把 ClientWebSocket 置成 Aborted ——
            //    真机日志：每 3 秒「连上 → 断线 → 重连」无限循环（一次弹幕都收不到）。
            using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            var keeper = Task.Run(async () =>
            {
                while (!sessionCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(5), sessionCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    try
                    {
                        if ((DateTime.UtcNow - lastHeartbeat).TotalSeconds >= 25)
                        {
                            lastHeartbeat = DateTime.UtcNow;
                            await ws.SendAsync(new ArraySegment<byte>(pack(2, Array.Empty<byte>())),
                                WebSocketMessageType.Binary, true, sessionCts.Token).ConfigureAwait(false);
                        }

                        if ((DateTime.UtcNow - lastInfo).TotalSeconds >= 45)
                        {
                            lastInfo = DateTime.UtcNow;
                            await refreshRoomInfoAsync().ConfigureAwait(false);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception e)
                    {
                        SwaetLog.Warn(e, "[直播] 心跳/状态刷新失败（已忽略）");
                    }
                }
            }, sessionCts.Token);

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        Status = "服务器关闭连接";
                        return true;
                    }

                    frame.Write(buffer, 0, result.Count);

                    if (!result.EndOfMessage)
                        continue;

                    byte[] data = frame.ToArray();
                    frame.SetLength(0);

                    handleFrame(data);

                    if (ws.State != WebSocketState.Open)
                        return true;
                }
            }
            finally
            {
                sessionCts.Cancel();

                try
                {
                    await keeper.ConfigureAwait(false);
                }
                catch
                {
                    // ignore
                }
            }

            return true;
        }

        private void handleFrame(byte[] data)
        {
            foreach ((int op, int ver, byte[] payload) in unpack(data))
            {
                switch (op)
                {
                    case 8:
                        try
                        {
                            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(payload));
                            int code = doc.RootElement.TryGetProperty("code", out var c) ? c.GetInt32() : -1;

                            if (code != 0)
                                SwaetLog.Warn($"[直播] 认证被拒（code={code}）");
                        }
                        catch
                        {
                            // ignore
                        }

                        break;

                    case 5:
                        parseNotify(ver, payload);
                        break;
                }
            }
        }

        private void parseNotify(int ver, byte[] payload)
        {
            if (ver == 2)
            {
                byte[] inner;

                try
                {
                    using var input = new MemoryStream(payload);
                    using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                    using var output = new MemoryStream();
                    zlib.CopyTo(output);
                    inner = output.ToArray();
                }
                catch (Exception e)
                {
                    SwaetLog.Warn(e, "[直播] 解压弹幕包失败");
                    return;
                }

                foreach ((int op, int subVer, byte[] sub) in unpack(inner))
                {
                    if (op != 5)
                        continue;

                    if (subVer == 2)
                        parseNotify(2, sub);
                    else
                        parseJson(sub);
                }

                return;
            }

            if (ver == 3)
                return;   // brotli（我们只要 protover=2，正常不会走到这里）

            parseJson(payload);
        }

        private void parseJson(byte[] raw)
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;

                if (!root.TryGetProperty("cmd", out var cmdEl))
                    return;

                string cmd = cmdEl.GetString() ?? "";

                if (cmd.StartsWith("DANMU_MSG", StringComparison.Ordinal))
                {
                    if (!root.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Array)
                        return;

                    if (info.GetArrayLength() < 2)
                        return;

                    string text = info[1].GetString() ?? "";
                    string user = "";

                    try
                    {
                        if (info.GetArrayLength() > 2 && info[2].ValueKind == JsonValueKind.Array && info[2].GetArrayLength() > 1)
                            user = info[2][1].GetString() ?? "";
                    }
                    catch
                    {
                        // ignore
                    }

                    if (string.IsNullOrWhiteSpace(text))
                        return;

                    long at = DateTimeOffset.Now.ToUnixTimeMilliseconds();

                    try
                    {
                        if (info.GetArrayLength() > 0 && info[0].ValueKind == JsonValueKind.Array
                                                      && info[0].GetArrayLength() > 4)
                            at = info[0][4].GetInt64();
                    }
                    catch
                    {
                        // ignore
                    }

                    pending.Enqueue(new LiveDanmu
                    {
                        User = user.Trim(),
                        Text = text.Trim(),
                        AtMs = at,
                        Key = $"{at}|{user}|{text}",
                    });

                    Interlocked.Increment(ref Received);
                    LiveStatus = 1;
                    Status = "直播中";
                }
                else if (cmd.StartsWith("LIVE", StringComparison.Ordinal))
                {
                    LiveStatus = 1;
                    Status = "直播中";
                }
                else if (cmd.StartsWith("PREPARING", StringComparison.Ordinal))
                {
                    LiveStatus = 0;
                    Status = "下播了";
                    SwaetLog.Log("[直播] 主播下播了（PREPARING）");
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[直播] 解析弹幕失败（已跳过）");
            }
        }

        private async Task<(string token, string host, int port)> getConfAsync()
        {
            try
            {
                string url = $"https://api.live.bilibili.com/room/v1/Danmu/getConf?room_id={roomId}&platform=pc&player=web";
                string json = await http.GetStringAsync(url).ConfigureAwait(false);

                using var doc = JsonDocument.Parse(json);

                if (!doc.RootElement.TryGetProperty("data", out var data))
                    return ("", "", 443);

                string token = data.TryGetProperty("token", out var t) ? t.GetString() ?? "" : "";

                if (!data.TryGetProperty("host_server_list", out var hosts) || hosts.ValueKind != JsonValueKind.Array
                                                                           || hosts.GetArrayLength() == 0)
                    return (token, "", 443);

                var first = hosts[0];
                string host = first.TryGetProperty("host", out var h) ? h.GetString() ?? "" : "";
                int port = first.TryGetProperty("wss_port", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 443;

                if (port <= 0)
                    port = 443;

                return (token, host, port);
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[直播] 拿弹幕 token 失败");
                return ("", "", 443);
            }
        }

        private async Task refreshRoomInfoAsync()
        {
            try
            {
                string url = $"https://api.live.bilibili.com/room/v1/Room/get_info?room_id={roomId}";
                string json = await http.GetStringAsync(url).ConfigureAwait(false);

                using var doc = JsonDocument.Parse(json);

                if (doc.RootElement.TryGetProperty("code", out var code) && code.GetInt32() != 0)
                    return;

                if (!doc.RootElement.TryGetProperty("data", out var data))
                    return;

                if (data.TryGetProperty("live_status", out var live) && live.ValueKind == JsonValueKind.Number)
                {
                    LiveStatus = live.GetInt32() == 1 ? 1 : 0;
                    Status = LiveStatus == 1 ? "直播中" : "未开播";
                }

                if (data.TryGetProperty("title", out var title))
                    Title = (title.GetString() ?? "").Trim();
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[直播] 读直播间状态失败");
            }
        }

        /// <summary>打一个协议包（16 字节头，全部大端）。</summary>
        private static byte[] pack(int op, byte[] payload, int ver = 1)
        {
            var buf = new byte[16 + payload.Length];
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0, 4), (uint)(16 + payload.Length));
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4, 2), 16);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), (ushort)ver);
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), (uint)op);
            BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(12, 4), 1);
            Array.Copy(payload, 0, buf, 16, payload.Length);
            return buf;
        }

        /// <summary>把一坨字节拆成若干包。</summary>
        private static IEnumerable<(int op, int ver, byte[] payload)> unpack(byte[] buf)
        {
            int i = 0;

            while (i + 16 <= buf.Length)
            {
                uint total = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(i, 4));
                int headerLen = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(i + 4, 2));
                int ver = BinaryPrimitives.ReadUInt16BigEndian(buf.AsSpan(i + 6, 2));
                uint op = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(i + 8, 4));

                if (total < 16 || headerLen < 16 || i + total > buf.Length)
                    yield break;

                int payloadLen = (int)total - headerLen;
                var payload = new byte[Math.Max(0, payloadLen)];

                if (payloadLen > 0)
                    Array.Copy(buf, i + headerLen, payload, 0, payloadLen);

                yield return ((int)op, ver, payload);

                i += (int)total;
            }
        }

        public void Dispose()
        {
            try
            {
                cts.Cancel();
                dropSocket();
                worker?.Wait(TimeSpan.FromSeconds(3));
            }
            catch
            {
                // ignore
            }

            try
            {
                http.Dispose();
            }
            catch
            {
                // ignore
            }
        }
    }

    /// <summary>
    /// 直播弹幕 → 短期记忆。
    ///
    /// 用户 2026-10-23 第 1 条：「如果有直播的评论，**隔段时间**将直播的评论加入短期记忆」。
    /// 所以这里不是每条都记（那会把她的对话挤爆），而是：
    ///   • 弹幕先攒在缓冲里（去重）；
    ///   • 每 `LiveFlushSeconds` 秒把最多 N 条拼成**一条**记忆写进去，并标明是「直播间观众」说的；
    ///   • 权重给得很低（1.2），攒多了先丢它，不会顶掉主人真正说过的话。
    /// </summary>
    public sealed class SwaetLive
    {
        public static readonly SwaetLive Instance = new();

        private readonly List<LiveDanmu> buffer = new();
        private readonly HashSet<string> seen = new();
        private readonly Queue<string> seenOrder = new();

        private SwaetLiveChat? chat;
        private DateTime lastFlush = DateTime.UtcNow;
        private DateTime lastDetect = DateTime.MinValue;
        private int loggedSamples;

        /// <summary>已经从直播姬日志里捡到的房间号（0 = 还没捡到）。</summary>
        public int AutoRoomId { get; private set; }

        /// <summary>检测到的直播软件名（没开就是空）。</summary>
        public string Software { get; private set; } = "";

        /// <summary>检测命中时那份日志的路径（面板上显示，方便排查）。</summary>
        public string LogPath { get; private set; } = "";

        /// <summary>已经汇入短期记忆几次 / 累计多少条评论。</summary>
        public int FlushedBatches { get; private set; }

        public int FlushedComments { get; private set; }

        /// <summary>缓冲里还攒着多少条。</summary>
        public int PendingCount
        {
            get
            {
                lock (buffer)
                    return buffer.Count;
            }
        }

        public int ReceivedTotal => chat?.Received ?? 0;

        public string ChatStatus => chat?.Status ?? "未开始";

        public int ChatLive => chat?.LiveStatus ?? -1;

        public string ChatTitle => chat?.Title ?? "";

        public bool Running => chat != null;

        /// <summary>现在该用哪个房间号：设置里手填的优先，其次从直播姬日志里捡的。</summary>
        public int EffectiveRoom(SwaetConfig cfg)
        {
            if (cfg.LiveRoomId > 0)
                return cfg.LiveRoomId;

            return AutoRoomId;
        }

        /// <summary>
        /// 每帧调一次（游戏线程）。只做很轻的事：偶尔重新检测、把队列里的弹幕收进缓冲、
        /// 到点了拼一条记忆。真正的网络全在后台线程。
        /// </summary>
        public void Tick(SwaetConfig cfg, SwaetMemory? memory)
        {
            if (!cfg.Enabled || !cfg.LiveChatEnabled)
            {
                stopChat();
                return;
            }

            var now = DateTime.UtcNow;

            // ---- 1) 重新找直播软件 / 房间号（60 秒一次）----
            if ((now - lastDetect).TotalSeconds >= 60)
            {
                lastDetect = now;
                detect(cfg);
            }

            int room = EffectiveRoom(cfg);

            // ---- 2) 该连就连 ----
            if (room > 0)
            {
                if (chat == null)
                {
                    chat = new SwaetLiveChat(room);
                    chat.Start();
                    SwaetLog.Log($"[直播] 开始收弹幕（房间 {room}）→ 每 {Math.Max(30, cfg.LiveFlushSeconds)} 秒把评论汇入短期记忆");
                }
                else if (chat.RoomId != room)
                {
                    chat.SetRoom(room);
                }
            }
            else if (chat == null)
            {
                // 还没房间号：什么都不做，等下一次检测
                return;
            }
            else
            {
                stopChat();
                return;
            }

            // ---- 3) 收弹幕 ----
            if (chat != null)
            {
                foreach (var d in chat.Drain())
                {
                    lock (buffer)
                    {
                        if (!seen.Add(d.Key))
                            continue;

                        seenOrder.Enqueue(d.Key);

                        while (seen.Count > 400 && seenOrder.Count > 0)
                            seen.Remove(seenOrder.Dequeue());

                        if (buffer.Count >= 200)
                            buffer.RemoveAt(0);

                        buffer.Add(d);

                        // 连上之后先打几条，方便真机确认"她真的听见了"（之后只在汇入时打）
                        if (loggedSamples < 5)
                        {
                            loggedSamples++;
                            SwaetLog.Log($"[直播] 收到弹幕（第 {loggedSamples} 条）：{d.User}：{d.Text}");
                        }
                    }
                }
            }

            // ---- 4) 到点了就汇入短期记忆 ----
            int flushSec = Math.Max(30, cfg.LiveFlushSeconds);

            if ((now - lastFlush).TotalSeconds >= flushSec)
                Flush(memory, cfg);
        }

        /// <summary>把攒着的评论写成**一条**短期记忆（游戏线程）。</summary>
        public int Flush(SwaetMemory? memory, SwaetConfig cfg)
        {
            List<LiveDanmu> batch;

            lock (buffer)
            {
                if (buffer.Count == 0)
                {
                    lastFlush = DateTime.UtcNow;
                    return 0;
                }

                int take = Math.Clamp(cfg.LiveMaxPerFlush, 1, 20);
                batch = buffer.Take(take).ToList();
                buffer.RemoveRange(0, Math.Min(take, buffer.Count));
                lastFlush = DateTime.UtcNow;
            }

            string body = string.Join("；", batch.Select(d =>
                $"{(string.IsNullOrWhiteSpace(d.User) ? "观众" : d.User)}：{clip(d.Text)}"));

            string text = $"〔直播间观众〕刚才直播间里有人在说话（{batch.Count} 条）：{body}";

            try
            {
                memory?.AddLive(text);
                FlushedBatches++;
                FlushedComments += batch.Count;
                SwaetLog.Log($"[直播] 已把 {batch.Count} 条直播评论写进短期记忆（累计 {FlushedComments} 条 / {FlushedBatches} 次）：{body}");
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[直播] 写短期记忆失败");
            }

            return batch.Count;
        }

        /// <summary>面板上的「立即汇入一次」按钮用。</summary>
        public int FlushNow(SwaetMemory? memory, SwaetConfig cfg) => Flush(memory, cfg);

        private static string clip(string text)
        {
            if (string.IsNullOrEmpty(text))
                return "";

            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= 60 ? text : text.Substring(0, 60) + "…";
        }

        private void detect(SwaetConfig cfg)
        {
            Software = SwaetLiveDetect.RunningSoftware() ?? "";

            if (!cfg.LiveAutoDetect && cfg.LiveRoomId > 0)
                return;

            int room = SwaetLiveDetect.FindRoomId(out string logPath);

            if (room > 0)
            {
                LogPath = logPath;

                if (room != AutoRoomId)
                {
                    AutoRoomId = room;
                    SwaetLog.Log($"[直播] 检测到 {Software}（直播姬日志里的房间号 = {room}）");
                }
            }
            else if (AutoRoomId == 0)
            {
                SwaetLog.Log($"[直播] 还没找到直播间号（直播姬开一次播就会写进日志；也可以在面板里手填）");
            }
        }

        private void stopChat()
        {
            var c = chat;

            if (c == null)
                return;

            chat = null;

            try
            {
                c.Dispose();
                SwaetLog.Log("[直播] 已停止收弹幕");
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>面板上那行状态文字。</summary>
        public string StatusText(SwaetConfig cfg)
        {
            if (!cfg.LiveChatEnabled)
                return "已关闭";

            string soft = string.IsNullOrEmpty(Software)
                ? (SwaetLiveDetect.LiveHimeInstalled() ? "哔哩哔哩直播姬（没开）" : "没找到直播软件")
                : Software;

            int room = EffectiveRoom(cfg);
            string roomText = room > 0 ? $"房间 {room}" : "房间：还没找到";

            string live = ChatLive switch
            {
                1 => "直播中",
                0 => "未开播",
                _ => chat == null ? "未连接" : "状态未知",
            };

            var sb = new StringBuilder();
            sb.Append($"{soft} · {roomText} · {live}");

            if (chat != null && !string.IsNullOrEmpty(chat.Title))
                sb.Append($" · 标题「{chat.Title}」");

            sb.Append($" · 待汇入 {PendingCount} 条 / 已记 {FlushedComments} 条（{FlushedBatches} 次）");

            // 出错/断开才把细节补在后面（"直播中/未开播"上面已经写过一遍了，别重复）
            if (chat != null && !string.IsNullOrEmpty(chat.Status)
                             && chat.Status != "直播中" && chat.Status != "未开播")
                sb.Append($" · {chat.Status}");

            return sb.ToString();
        }
    }
}
