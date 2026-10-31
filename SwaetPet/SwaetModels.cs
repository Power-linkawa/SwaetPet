using System;

namespace SwaetPet
{
    /// <summary>
    /// DeepSeek 官方模型名策略。
    ///
    /// 官方从 2026-09-10 起用 <c>deepseek-flash</c> 作为 **DeepSeek-V4.1-Flash** 的入口；
    /// 2026-10-17 又把它升级到 **V4.1-Flash-1017**，官方原话是
    /// 「API calling method and pricing remain unchanged — simply use `deepseek-flash`
    ///   to access the latest model」。
    ///
    /// 所以这里**不写死版本号**：官方接口永远发 <c>deepseek-flash</c>；
    /// 老名字（deepseek-chat / deepseek-reasoner / deepseek-v4-flash / ...）全部迁移到它。
    /// 第三方 OpenAI 兼容端点不受影响（它们自己的模型名走「自定义模型名」）。
    /// </summary>
    public static class SwaetModels
    {
        /// <summary>官方最新 Flash 的别名 —— 服务端会自动指向最新版本。</summary>
        public const string Latest = "deepseek-flash";

        /// <summary>官方最新 Pro 的别名（V4-Pro GA，2026-08-13；和 Flash 是两个分支）。</summary>
        public const string Pro = "deepseek-v4-pro";

        /// <summary>设置里保留的官方选项：两个都是各自分支的「最新」，没有退役老名字。</summary>
        public static readonly string[] Current = { Latest, Pro };

        /// <summary>设置面板里显示的说明。</summary>
        public const string LatestLabel = "deepseek-flash（最新 V4.1 Flash，官方自动升级）";

        /// <summary>Pro 的说明。</summary>
        public const string ProLabel = "deepseek-v4-pro（最新 V4 Pro，更贵更慢）";

        /// <summary>这个地址是不是 DeepSeek 官方接口。</summary>
        public static bool IsOfficialEndpoint(string? url)
            => (url ?? "").Contains("deepseek", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 官方接口下强制用最新别名；第三方接口保留用户填的模型名。
        /// 注意：`CustomModel` 非空时由调用方优先使用，不经过这里。
        /// </summary>
        public static string Resolve(string? model, bool official)
        {
            if (!official)
                return string.IsNullOrWhiteSpace(model) ? Latest : model.Trim();

            string m = (model ?? "").Trim();

            // Pro 是另一个仍然在售的最新分支，保留用户的选择；
            // 其余的官方老名字（chat / reasoner / v4-flash…）统一迁到最新 Flash。
            return string.Equals(m, Pro, StringComparison.OrdinalIgnoreCase) ? Pro : Latest;
        }

        /// <summary>老配置里的名字（仅用于迁移日志/测试）。</summary>
        public static bool IsLegacy(string? model)
        {
            if (string.IsNullOrWhiteSpace(model))
                return true;

            return model.Trim().ToLowerInvariant() is
                "deepseek-chat" or "deepseek-reasoner" or
                "deepseek-v4-flash" or "deepseek-v4-flash-vision-exp";
        }
    }
}
