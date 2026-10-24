using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using osu.Game.Beatmaps;

namespace SwaetPet
{
    /// <summary>
    /// 读一张谱面的 **.osu 原文**。
    ///
    /// 为什么要它：本地难度那一套（Sunny / Azusa / LN 窗口）是照抄 ManiaMapAnalyser 的，
    /// 而它**整套都是从 .osu 文本解析出来的**（`js/parser/osuFileParser.js`）。
    /// 只有拿到同一份输入，我们的数值才会和它卡片上的一模一样 ——
    /// 尤其是 Azusa（要吃 noteTypes/noteEnds）和 LN 窗口（要吃 [TimingPoints] 判 SV）。
    ///
    /// ⚠️⚠️ 真机上踩到的坑（v0.4.24 装机后第一次选图就中了）：
    ///   <c>WorkingBeatmap.GetStream(storagePath)</c> 的参数是**文件仓库里的路径**，
    ///   **不是** <c>BeatmapInfo.Path</c> 那个文件名 —— lazer 自己也是先转换再用：
    ///   <code>
    ///   // osu.Game/Beatmaps/WorkingBeatmapCache.cs 里 BeatmapManagerWorkingBeatmap.GetBeatmap()
    ///   string fileStorePath = BeatmapSetInfo.GetPathForFile(BeatmapInfo.Path);
    ///   var stream = GetStream(fileStorePath);
    ///   </code>
    ///   我一开始直接传了文件名 → <c>resources.Files.GetStream(文件名)</c> 找不到 → **返回 null**，
    ///   而我又写了 <c>if (stream == null) return null;</c> —— 于是**一声不响**退回老路子：
    ///   真机日志里只有 `来源 区间表`，Azusa 和 LN 窗口都像没搬进来一样，没有任何报错可查。
    ///
    /// 所以这个类现在有两条硬规则：
    ///   1. **先 <c>GetPathForFile</c> 再 <c>GetStream</c>**（和 lazer 一样）；
    ///   2. 任何一条路走不通都要**留下日志**（每张图只打一次、把整条决策链都写出来），
    ///      绝不允许静默退化。
    /// </summary>
    internal static class BeatmapText
    {
        /// <summary>已经打过日志的谱面 key（同一张图不刷屏）。</summary>
        private static string loggedKey = "";

        /// <summary>
        /// 读不到就返回 null（**不抛异常**）。调用方拿不到原文时会退回「只报 Sunny 那几个数」的老路子，
        /// 那时米档位来自区间表、**和面板卡片对不上** —— 所以这里必须把原因写进日志。
        /// </summary>
        public static string? TryRead(WorkingBeatmap? working)
        {
            if (working == null)
                return null;

            var info = working.BeatmapInfo;

            if (info == null)
            {
                emit("null", new List<string> { "BeatmapInfo 是 null" });
                return null;
            }

            string key = $"{info.OnlineID}|{info.Hash}|{info.Path}";
            string name = info.Path ?? "";
            var notes = new List<string>();

            if (string.IsNullOrWhiteSpace(name))
            {
                notes.Add("BeatmapInfo.Path 是空的");
                emit(key, notes);
                return null;
            }

            notes.Add($"谱面「{name}」");

            // ---------- ① lazer 自己的读法：文件名 → 文件仓库路径 → GetStream ----------
            try
            {
                string? storePath = working.BeatmapSetInfo?.GetPathForFile(name);

                if (string.IsNullOrEmpty(storePath))
                {
                    notes.Add("① 谱面集里找不到这个文件名（GetPathForFile 返回空）");
                }
                else
                {
                    using var stream = working.GetStream(storePath);

                    if (stream == null)
                    {
                        notes.Add($"① GetStream 返回 null（仓库路径 {storePath}）");
                    }
                    else
                    {
                        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                        string text = reader.ReadToEnd();

                        if (text.Length > 0)
                        {
                            notes.Add($"① ✓ {text.Length} 字（仓库路径 {storePath}）");
                            emit(key, notes);
                            return text;
                        }

                        notes.Add($"① 仓库路径 {storePath} 读出来是空的");
                    }
                }
            }
            catch (Exception e)
            {
                notes.Add($"① 走仓库路径读失败：{e.GetType().Name} - {e.Message}");
            }

            // ---------- ② 兜底：拿 SHA-256 直接去文件仓库里找（不经过 lazer） ----------
            try
            {
                string? root = SwaetPlugin.Instance?.Storage?.GetFullPath(".");
                string hash = info.Hash ?? "";

                if (root != null && hash.Length >= 3)
                {
                    string candidate = Path.Combine(root, "files", hash.Substring(0, 1), hash.Substring(0, 2), hash);

                    if (File.Exists(candidate))
                    {
                        string text = File.ReadAllText(candidate);

                        if (text.Length > 0)
                        {
                            notes.Add($"② ✓ {text.Length} 字（兜底：直接读文件仓库）");
                            emit(key, notes);
                            return text;
                        }

                        notes.Add($"② 兜底：{candidate} 是空的");
                    }
                    else
                    {
                        notes.Add($"② 兜底：文件仓库里没有 {candidate}");
                    }
                }
                else if (root == null)
                {
                    notes.Add("② 兜底：拿不到游戏存储根目录");
                }
                else
                {
                    notes.Add($"② 兜底：谱面 Hash 不完整（「{hash}」）");
                }
            }
            catch (Exception e)
            {
                notes.Add($"② 兜底读文件仓库也失败了：{e.GetType().Name} - {e.Message}");
            }

            notes.Add("⚠️ 这次没读到 .osu 原文 → 米档位/面档位只能退回区间表（会和面板卡片不一致）");
            emit(key, notes);
            return null;
        }

        /// <summary>同一张图只把整条决策链打一次（成功/失败都打，避免没有证据）。</summary>
        private static void emit(string key, List<string> notes)
        {
            if (key == loggedKey)
                return;

            loggedKey = key;

            foreach (string note in notes)
                SwaetLog.Log($"[读谱] {note}");
        }
    }
}
