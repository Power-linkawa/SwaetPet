using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// **输出评审**（2026-11-07 实验）。
    ///
    /// 原来的闸门是散着的：数字闸门、键型闸门、AI 味清理、泄漏清理各管一段，
    /// 但「这句话说出口之后，要不要写进记忆」没有统一判断 —— 于是
    /// `我尽量说得自然些，别像个念稿的` 会被原样存进 history，下一轮再学一遍。
    ///
    /// 这个类只做两件事：
    ///   1. 把已经能确定性清理的内部数据 / 自我解释清掉；
    ///   2. 判断这句**值不值得进记忆**（空、泄漏、纯自我解释的不进）。
    ///
    /// ⚠️ 不替代原有闸门，也不改她真正想说的内容；只是记忆写入口的最后一关。
    /// </summary>
    public static class SwaetCritic
    {
        public sealed class Result
        {
            public string Text = "";
            public bool Changed;
            public bool MemoryWorthy;
            public string Issue = "";
        }

        public static Result Review(string? text)
        {
            var r = new Result { Text = text ?? "" };

            if (string.IsNullOrWhiteSpace(r.Text))
                return r;

            string t = r.Text;

            if (SwaetLeakGate.Find(t) is { } leak)
            {
                t = SwaetLeakGate.Clean(t);
                r.Changed = true;
                r.Issue = "内部数据：" + leak;
            }

            if (SwaetVoiceGate.Find(t) is { } voice)
            {
                t = SwaetVoiceGate.Clean(t);
                r.Changed = true;
                r.Issue = r.Issue.Length > 0 ? r.Issue + " / " + voice : voice;
            }

            // 明确的“我是 AI / 我在解释设定”不进记忆，免得下一轮照着学。
            if (MentionsSelfMechanism(t))
            {
                r.MemoryWorthy = false;
                r.Issue = r.Issue.Length > 0 ? r.Issue + " / 自我机制" : "自我机制";
                r.Text = t;
                return r;
            }

            r.Text = t;
            r.MemoryWorthy = !string.IsNullOrWhiteSpace(t) && !SwaetLeakGate.IsLeak(t);
            return r;
        }

        private static bool MentionsSelfMechanism(string t)
        {
            foreach (string mark in new[]
                     {
                         "作为 AI", "作为AI", "我是一个 AI", "我是一个AI", "语言模型",
                         "我的设定是", "系统提示里说", "提示词里说", "我被设定成",
                     })
            {
                if (t.Contains(mark, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
