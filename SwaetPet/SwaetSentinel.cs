using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// **插件/界面哨兵**（用户 2026-10-24 第 4 条：「监视游戏界面，自主发现问题并解决」）。
    ///
    /// 这里监控的是**插件和界面状态**，不是替玩家操作游戏：
    ///   • 她卡在「正在想」超过一分半 → 把 Busy 放掉（否则她再也不说话）；
    ///   • 该显示却透明 → 调 <see cref="PetOverlay.HealIfInvisible"/>；
    ///   • 选歌界面有图却没算出难度 → 补算一次（聊天问数据才不会“不知道”）；
    ///   • 打图状态 8 秒没采样 / 30 秒没更新 → 强制重采一次；
    ///   • 界面长时间认不出来 → 只记日志（不乱猜、不乱动）。
    ///
    /// 所有动作都有 20 秒冷却，避免她自己把自己修得来回抖。
    /// 纯判断在 <see cref="Evaluate"/>，测试直接喂快照。
    /// </summary>
    public static class SwaetSentinel
    {
        public enum Repair
        {
            ResetBusy,
            ShowOverlay,
            RecomputeDifficulty,
            ResetWatcher,
        }

        /// <summary>一次检查看到的状态。</summary>
        public sealed class Snapshot
        {
            public bool Busy;
            public long BusyMs;
            public bool InGameplay;
            public bool InSongSelect;
            public bool OverlayWanted;
            public bool OverlayVisible;
            public bool HasMap;
            public bool HasDifficulty;
            public long LastPollAgeMs;
            public long GameplayIdleMs;
            public string ScreenLabel = "";
        }

        private static readonly Dictionary<Repair, long> lastAction = new();
        private static long lastUnknownLog;

        /// <summary>纯判断：哪些问题该修（按优先级）。</summary>
        public static List<Repair> Evaluate(Snapshot s)
        {
            var list = new List<Repair>();

            if (s.Busy && s.BusyMs > 90_000)
                list.Add(Repair.ResetBusy);

            if (s.OverlayWanted && !s.OverlayVisible)
                list.Add(Repair.ShowOverlay);

            if (s.InSongSelect && s.HasMap && !s.HasDifficulty)
                list.Add(Repair.RecomputeDifficulty);

            if (s.InGameplay && (s.LastPollAgeMs > 8_000 || s.GameplayIdleMs > 30_000))
                list.Add(Repair.ResetWatcher);

            return list;
        }

        /// <summary>线上入口：由 <see cref="SwaetIdle"/> 每秒调一次。</summary>
        public static void Tick(SwaetPlugin plugin)
        {
            try
            {
                var brain = plugin.Brain;
                var idle = plugin.Idle;
                var watcher = plugin.Watcher;
                var overlay = plugin.PetOverlay;

                if (brain == null || idle == null || overlay == null)
                    return;

                var snap = new Snapshot
                {
                    Busy = brain.Busy,
                    BusyMs = brain.BusyMs,
                    InGameplay = watcher?.InGameplay == true,
                    InSongSelect = SwaetSenses.CurrentScreenLabel == "选歌界面",
                    OverlayWanted = overlay.WantedVisible,
                    OverlayVisible = overlay.Alpha > 0.02f,
                    HasMap = idle.CurrentMapName.Length > 0,
                    HasDifficulty = idle.CurrentDifficulty != null,
                    LastPollAgeMs = watcher?.LastPollAgeMs ?? -1,
                    GameplayIdleMs = watcher?.GameplayIdleMs ?? -1,
                    ScreenLabel = SwaetSenses.CurrentScreenLabel,
                };

                foreach (var repair in Evaluate(snap))
                {
                    if (cooling(repair))
                        continue;

                    lastAction[repair] = Environment.TickCount64;

                    switch (repair)
                    {
                        case Repair.ResetBusy:
                            brain.ResetBusy();
                            SwaetLog.Log("[哨兵] 她卡在「正在想」超过一分半 → 已放掉，下一句能正常回");
                            break;

                        case Repair.ShowOverlay:
                            overlay.HealIfInvisible();
                            SwaetLog.Log("[哨兵] 该显示却透明 → 已补显示");
                            break;

                        case Repair.RecomputeDifficulty:
                            idle.EnsureDifficultyReady();
                            SwaetLog.Log("[哨兵] 选歌界面有图但没难度 → 补算一次（聊天问数据才有得答）");
                            break;

                        case Repair.ResetWatcher:
                            watcher?.RecoverStale();
                            SwaetLog.Log("[哨兵] 打图采样超过 8 秒没动 / 30 秒没更新 → 强制重采");
                            break;
                    }
                }

                // 界面长时间认不出来：只记一次日志，不乱猜。
                if (snap.ScreenLabel == "别的界面"
                    && Environment.TickCount64 - lastUnknownLog > 300_000)
                {
                    lastUnknownLog = Environment.TickCount64;
                    SwaetLog.Log("[哨兵] 界面暂时认不出来（会继续等，不乱猜也不乱动）");
                }
            }
            catch (Exception e)
            {
                SwaetLog.Warn(e, "[哨兵] 检查失败（已忽略）");
            }
        }

        private static bool cooling(Repair repair)
            => lastAction.TryGetValue(repair, out long at) && Environment.TickCount64 - at < 20_000;

        /// <summary>测试用：清空动作冷却。</summary>
        public static void Reset()
        {
            lastAction.Clear();
            lastUnknownLog = 0;
        }
    }
}
