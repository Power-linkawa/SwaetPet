using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// **话题锁** —— 用户 2026-10-03：
    /// 「她做的所有事情和我说的话都该被加权存入记忆中，防止她出现说不合时宜的话的情况；
    ///  举例：刚和她说完心情不好她马上开始谈图的数据，一个话题没结束就说下一个话题。
    ///  可能的解决方案：当在谈起一个话题时，暂时暂停她对游戏数据的评价，
    ///  直到当前话题结束且短时间不会出现新的话题」。
    ///
    /// 做法：
    ///   • 主人说了**关于他自己的事**（心情/生活/身体/工作学习…）→ 进入**个人话题**，
    ///     并从这一刻起**暂停一切游戏数据评价**（打图中的连击/miss/准度、结算评价、选歌闲聊、
    ///     读图评论）——那些都被 <see cref="SwaetBrain.Comment"/> 这一道口子挡住；
    ///   • 主人**自己转回游戏**（问难度/问数据/聊这张图）→ 话题结束，立刻恢复；
    ///   • 他**一段时间没再说话**（<see cref="HoldMs"/>，默认 3 分钟）→ 视为话题结束，恢复；
    ///   • 这期间她**不许另起话题**（主动开口全被挡住），所以不会"一个话题没结束就说下一个"。
    ///
    /// ⚠️ 用 <see cref="Environment.TickCount64"/> 而不是 osu 的 <c>Time.Current</c>：
    ///    这个类会被更新线程和后台任务同时摸到，墙钟更省事（而且不依赖游戏树）。
    /// </summary>
    public static class SwaetTopic
    {
        /// <summary>主人不说话多久之后算「这个话题结束了」。测试里会改小。</summary>
        public static double HoldMs = 180_000;

        /// <summary>当前话题：None / Personal / Game。</summary>
        public static string Current { get; private set; } = "none";

        private static long until;
        private static long startedAt;

        /// <summary>这一轮个人话题是从哪句话开始的（日志/排查用）。</summary>
        public static string Label { get; private set; } = "";

        /// <summary>现在是不是正卡在「主人的事」这个话题里。</summary>
        public static bool Locked => Current == "personal" && Environment.TickCount64 < until;

        /// <summary>还剩多久解锁（毫秒，给日志用）。</summary>
        public static long RemainingMs => Locked ? Math.Max(0, until - Environment.TickCount64) : 0;

        /// <summary>她能不能在这个节骨眼上聊游戏数据（打图评论 / 结算 / 选歌 / 读图都要问它）。</summary>
        public static bool GameTalkAllowed => !Locked;

        /// <summary>
        /// 主人说了一句话 → 更新话题状态。
        /// 判定顺序：**先看是不是在问游戏**（他自己转回来 = 话题结束），
        /// 再看是不是关于他自己的事（开/续个人话题），都不是就只是"他还在说话"（续期）。
        /// </summary>
        public static void OnUserText(string? text)
        {
            long now = Environment.TickCount64;

            if (string.IsNullOrWhiteSpace(text))
                return;

            // ① 他自己把话头转回游戏 → 个人话题结束，恢复游戏评价
            if (SwaetRemarkGate.AsksAboutGame(text!))
            {
                if (Current != "game")
                {
                    Current = "game";

                    if (Label.Length > 0)
                        SwaetLog.Log($"[话题] 主人自己转回游戏了 → 「{Label}」这个话题结束，恢复游戏评论");

                    Label = "";
                }

                until = 0;
                return;
            }

            // ② 关于他自己的事 → 开个人话题 / 续期
            string? hit = PersonalKeyword(text!);

            if (hit != null)
            {
                bool fresh = Current != "personal" || !Locked;
                Current = "personal";
                until = now + (long)Math.Max(50, HoldMs);

                if (fresh)
                {
                    startedAt = now;
                    Label = hit;
                    SwaetLog.Log($"[话题] 主人在说自己的事（「{hit}」）→ 暂停游戏数据评价，"
                                 + $"直到他转回游戏、或者 {HoldMs / 1000:F0} 秒没再说话");
                }
                else
                {
                    Label = hit;
                }

                return;
            }

            // ③ 既不是游戏也不是"他的事"：如果正在个人话题里，就当作还在聊 → 续期
            if (Locked)
                until = now + (long)Math.Max(50, HoldMs);
        }

        /// <summary>拼给模型的规矩（进 system prompt）。没锁就返回空串。</summary>
        public static string BuildPromptBlock()
        {
            if (!Locked)
                return "";

            return "【现在正在聊**主人的事**】（他说的是「" + Label + "」这一类）\n"
                   + "⚠️ 这件事没聊完之前：**不许转去聊游戏数据** —— 难度 / 档位 / 键型 / 占比 / 成绩 / "
                   + "这张图怎么样，**一个都不许主动提**；也**不许另起一个话题**。\n"
                   + "**也不许问「还打不打图 / 开不开图 / 游戏停没停」** —— 他现在说的是自己的事。\n"
                   + "先顺着他的话接：安慰、追问、陪他说，都要贴着他说的事；\n"
                   + "只有**他自己转回游戏**（问难度、问数据、聊这张图）时，你才可以跟着回去说游戏。";
        }

        /// <summary>测试用：清空状态。</summary>
        public static void Reset()
        {
            Current = "none";
            Label = "";
            until = 0;
            startedAt = 0;
        }

        /// <summary>测试用：把当前话题的期限直接推到现在之前（模拟"久没说话"）。</summary>
        public static void ForceExpire() => until = Environment.TickCount64 - 1;

        /// <summary>这一轮个人话题已经持续多久（秒）。</summary>
        public static double ElapsedSeconds
            => Current == "personal" && startedAt > 0 ? (Environment.TickCount64 - startedAt) / 1000.0 : 0;

        /// <summary>
        /// 「关于他自己的事」的关键词 —— 心情 / 身体 / 生活 / 工作学习 / 关系。
        /// ⚠️ 宁少勿滥：只收那些**明显不是在聊图**的词，免得把他随口一句「这图挺累的」当成心事。
        /// </summary>
        private static readonly string[] personal_words =
        {
            // 心情
            "心情", "难过", "难受", "不开心", "不高兴", "烦", "郁闷", "焦虑", "压力", "emo", "崩了",
            "委屈", "生气", "气死", "烦死", "想哭", "哭", "孤独", "寂寞", "空虚", "无聊",
            // 身体 / 作息
            "累", "疲惫", "好困", "困死", "失眠", "睡不着", "熬夜", "生病", "感冒", "发烧", "头疼",
            "肚子", "胃疼", "饿", "好饿", "晚饭", "午饭", "早饭", "吃饭", "吃了", "喝了",
            // 工作 / 学习
            "加班", "上班", "下班", "工作", "老板", "领导", "同事", "开会", "汇报", "ppt",
            "面试", "考试", "期末", "论文",
            "作业", "deadline", "ddl", "复习", "上课", "学校",
            // 生活 / 关系
            "家里人", "爸妈", "家里", "朋友", "同学", "对象", "女朋友", "男朋友", "分手", "吵架",
            "搬家", "下雨", "天气", "无聊死", "放假", "周末",
            // 开心也算（他也需要被接住，而不是被拉去聊图）
            "开心", "高兴", "好爽", "兴奋", "舒服", "顺利", "通过了", "赢了",
        };

        private static string? PersonalKeyword(string text)
        {
            foreach (string word in personal_words)
            {
                if (text.Contains(word, StringComparison.OrdinalIgnoreCase))
                    return word;
            }

            return null;
        }
    }
}
