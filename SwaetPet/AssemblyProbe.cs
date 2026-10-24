using System.Runtime.CompilerServices;

namespace SwaetPet
{
    /// <summary>
    /// 程序集被加载时立刻打印一行日志。
    /// 用途：区分「lazer 根本没加载这个 DLL」和「加载了但没创建图标」这两种情况。
    /// </summary>
    internal static class AssemblyProbe
    {
        [ModuleInitializer]
        internal static void Init()
        {
            SwaetLog.Log($"程序集已被加载（{typeof(AssemblyProbe).Assembly.GetName().Name}）");
        }
    }
}
