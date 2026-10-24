using System;
using System.Collections.Generic;

namespace SwaetPet
{
    /// <summary>
    /// **机制闸门** —— 用户 2026-10-04：
    /// 「这些算法，包括之前的算法（话题锁等）**不能出现在她的对话中**」。
    ///
    /// 背景：为了让她的表现准，我们往 system 里塞了一堆内部机制 ——
    /// 话题锁、权重、门槛、过段线、数字闸门、记忆块… 这些**她不该知道**。
    /// 但模型看到就会顺着说出来（"我按门槛判断的""我的权重表里…"），那就不是角色了。
    ///
    /// 所以和数字 / 档位 / 键型一样，加一道**代码层**的闸门：
    /// 回答里出现机制词 → 带着提醒重生成一次；还犯就交给调用方的兜底。
    ///
    /// ⚠️ 词表宁少勿滥：只收**人设绝对不会这么说话**的词。
    ///    「记忆」「规则」「话题」这类日常也说的词**不收**（会误伤正常台词）。
    /// </summary>
    public static class SwaetMetaGate
    {
        private static readonly string[] meta_words =
        {
            // 这几轮新加的机制
            "话题锁", "权重", "加权", "敏感度", "门槛", "阈值", "过段线", "闸门", "打分标准", "评分标准",
            // 模型/工程用语
            "提示词", "系统提示", "系统设定", "记忆库", "长期记忆", "短期记忆", "算法", "参数",
            "触发器", "插件", "代码", "机制", "上下文", "接口", "数据库", "模型",
        };

        /// <summary>找出回答里出现的机制词（去重，保序）。</summary>
        public static List<string> FindMeta(string? reply)
        {
            var hits = new List<string>();

            if (string.IsNullOrEmpty(reply))
                return hits;

            foreach (string word in meta_words)
            {
                if (reply!.Contains(word, StringComparison.OrdinalIgnoreCase) && !hits.Contains(word))
                    hits.Add(word);
            }

            return hits;
        }

        /// <summary>重生成时追加在她那句话后面的提醒。</summary>
        public static string BuildWarning(List<string> hits) =>
            $"\n\n（⚠️ 你上一句里出现了**你自己的机制**：{string.Join("、", hits)}。"
            + "这些**一个字都不许出现在你嘴里** —— 你是这个人，不是在解释系统。"
            + "**重说一句**：不许提规则 / 权重 / 门槛 / 话题锁 / 算法 / 参数 / 记忆块 / 系统提示 / 插件 / 代码；"
            + "主人要是问你怎么工作的，就用角色的话糊过去（「这是我的习惯嘛」「我记性好不行吗」），"
            + "不许解释原理。仍然 1~2 句、不超过 80 字。）";
    }
}
