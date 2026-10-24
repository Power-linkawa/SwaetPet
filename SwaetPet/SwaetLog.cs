using osu.Framework.Logging;

namespace SwaetPet
{
    /// <summary>
    /// 统一日志。全部写到 lazer 的日志里（osu! 主界面按 Ctrl+F2 可以看运行日志），
    /// 前缀统一为 [swaet]，方便排查。
    /// </summary>
    internal static class SwaetLog
    {
        private const string prefix = "[swaet] ";

        public static void Log(string message)
        {
            Logger.Log(prefix + message);
        }

        public static void Error(string message)
        {
            Logger.Log(prefix + message, level: LogLevel.Error);
        }

        public static void Error(System.Exception e, string message)
        {
            Logger.Error(e, prefix + message);
        }

        /// <summary>
        /// 提示级：只写日志，**不会**弹成 lazer 通知。
        /// ⚠️ lazer 会把 LogLevel.Error 的日志弹成屏幕右上角的通知，
        /// 所以"网络连不上 / 接口超时"这类常见问题一律用 Warn，
        /// 免得用户看到一堆"此错误已自动报告给开发团队"。
        /// </summary>
        public static void Warn(string message)
        {
            Logger.Log(prefix + message, level: LogLevel.Verbose);
        }

        public static void Warn(System.Exception e, string message)
        {
            Logger.Log(prefix + message + "：" + e.GetType().Name + " - " + e.Message, level: LogLevel.Verbose);
        }
    }
}
