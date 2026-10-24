using System;
using System.Linq;
using System.Reflection;
using osu.Game.Rulesets;

class ResCheck
{
    public static void Run(string dllPath)
    {
        Console.WriteLine("检查: " + dllPath);
        var asm = Assembly.LoadFrom(dllPath);
        Console.WriteLine("程序集名: " + asm.GetName().Name);
        Console.WriteLine("版本: " + asm.GetName().Version);
        Console.WriteLine("嵌入资源数: " + asm.GetManifestResourceNames().Length);
        Console.WriteLine();

        Type[] types;
        try
        {
            types = asm.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            Console.WriteLine("GetTypes 抛异常，已加载的类型：");
            types = e.Types.Where(t => t != null).ToArray()!;
            foreach (var le in e.LoaderExceptions.Take(3))
                Console.WriteLine("  加载失败原因: " + le?.Message);
        }

        Console.WriteLine($"共 {types.Length} 个类型：");
        foreach (var t in types)
            Console.WriteLine($"  {(t.IsPublic ? "public " : "internal")} {t.FullName}  基类={t.BaseType?.Name}");

        Console.WriteLine();
        var rulesets = types.Where(t => t.IsPublic && !t.IsAbstract && t.IsSubclassOf(typeof(Ruleset))).ToArray();
        Console.WriteLine($"可作为入口的 public Ruleset 子类: {rulesets.Length} 个");
        foreach (var r in rulesets)
        {
            Console.WriteLine("  → " + r.FullName);
            try
            {
                var inst = (Ruleset)Activator.CreateInstance(r)!;
                Console.WriteLine($"     实例化成功；ShortName={inst.ShortName}；API版本={inst.RulesetAPIVersionSupported}");
                var icon = inst.CreateIcon();
                Console.WriteLine($"     CreateIcon() 返回: {icon?.GetType().Name ?? "null"}");
            }
            catch (Exception e)
            {
                Console.WriteLine("     实例化/调用失败: " + e.GetType().Name + ": " + e.Message);
            }
        }
    }
}
