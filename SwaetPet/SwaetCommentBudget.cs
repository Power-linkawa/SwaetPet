using System;

namespace SwaetPet
{
    /// <summary>
    /// 按谱面长度决定「这一局最多主动评价几条」。
    ///
    /// 2026-11-07 用户建议：「打图时根据谱面长度产生不同数量评价」。
    /// 短图一两句就够，长图可以多给几个点；但绝不能无限——
    /// 以前 `MaxCommentsPerPlay=0` 是不限次数，一局长图能触发十几次 API 请求。
    ///
    /// 规则：约每 75 秒一条，最少 1 条，最多 8 条（含结算那条）。
    /// </summary>
    public static class SwaetCommentBudget
    {
        public const double SecondsPerComment = 75;
        public const int Min = 1;
        public const int Max = 8;

        public static int ForMap(double mapLengthSeconds)
        {
            if (double.IsNaN(mapLengthSeconds) || mapLengthSeconds <= 0)
                return 0;

            return Math.Clamp((int)Math.Ceiling(mapLengthSeconds / SecondsPerComment), Min, Max);
        }
    }
}
