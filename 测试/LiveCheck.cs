using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SwaetPet;

namespace SwaetTest
{
    /// <summary>
    /// 直播弹幕链路自检（和真机同一份代码）：
    ///   1) 能不能找到直播软件 / 从直播姬日志里捡到房间号；
    ///   2) 弹幕长连接能不能真收到弹幕；
    ///   3) 「到点把评论汇入短期记忆」能不能写出一条〔直播间观众〕记录。
    ///
    /// 用法：<c>SwaetTest.exe live [房间号] [秒数]</c>（不给房间号就用直播姬日志里那个）
    /// </summary>
    internal static class LiveCheck
    {
        public static int Run(string[] args)
        {
            int room = args.Length > 1 && int.TryParse(args[1], out int r) ? r : 0;
            int seconds = args.Length > 2 && int.TryParse(args[2], out int s) ? s : 12;

            Console.WriteLine("=== 1. 找直播软件 + 房间号 ===");

            string? soft = SwaetLiveDetect.RunningSoftware();
            bool installed = SwaetLiveDetect.LiveHimeInstalled();
            int logRoom = SwaetLiveDetect.FindRoomId(out string logPath);

            Console.WriteLine($"  运行中的直播软件 : {soft ?? "（没开）"}");
            Console.WriteLine($"  直播姬装没装     : {(installed ? "装了" : "没找到")}");
            Console.WriteLine($"  日志里的房间号   : {(logRoom > 0 ? logRoom.ToString() : "没捡到")}");
            Console.WriteLine($"  日志路径         : {logPath}");

            if (room <= 0)
                room = logRoom;

            if (room <= 0)
            {
                Console.WriteLine("  ✗ 没有可用房间号，后面的测试跳过");
                return 1;
            }

            var cfg = new SwaetConfig
            {
                LiveChatEnabled = true,
                LiveAutoDetect = false,
                LiveRoomId = room,
                LiveFlushSeconds = 30,
                LiveMaxPerFlush = 8,
            };

            var memory = new SwaetMemory();

            Console.WriteLine($"\n=== 2. 连弹幕（房间 {room}，{seconds} 秒）===");

            var deadline = DateTime.UtcNow.AddSeconds(seconds);

            while (DateTime.UtcNow < deadline)
            {
                SwaetLive.Instance.Tick(cfg, memory);
                Thread.Sleep(300);
            }

            Console.WriteLine($"  连接状态 : {SwaetLive.Instance.ChatStatus}");
            Console.WriteLine($"  直播状态 : {SwaetLive.Instance.ChatLive} （1=直播中 0=未开播 -1=未知）");
            Console.WriteLine($"  标题     : {SwaetLive.Instance.ChatTitle}");
            Console.WriteLine($"  收到弹幕 : {SwaetLive.Instance.ReceivedTotal} 条");
            Console.WriteLine($"  待汇入   : {SwaetLive.Instance.PendingCount} 条");
            Console.WriteLine($"  状态行   : {SwaetLive.Instance.StatusText(cfg)}");

            Console.WriteLine("\n=== 3. 汇入短期记忆 ===");

            int n = SwaetLive.Instance.FlushNow(memory, cfg);

            Console.WriteLine($"  本次汇入 : {n} 条");
            Console.WriteLine($"  已记累计 : {SwaetLive.Instance.FlushedComments} 条 / {SwaetLive.Instance.FlushedBatches} 次");

            var live = memory.History.Where(m => m.Content.StartsWith("〔直播间观众〕", StringComparison.Ordinal)).ToList();

            Console.WriteLine($"  短期记忆 : 共 {memory.History.Count} 条，其中直播 {live.Count} 条");

            foreach (var m in live)
                Console.WriteLine($"    [{m.Kind}/{m.Weight:0.0}] {m.Content}");

            bool ok = live.Count == (n > 0 ? 1 : 0);

            if (n > 0)
                ok &= live[0].Kind == "scene" && memory.HasLiveComments();

            Console.WriteLine(ok ? "  ✓ 直播评论已经按「一条记忆」写进去了" : "  ✗ 没写成记忆（看上面的数字）");

            return ok ? 0 : 1;
        }
    }
}
