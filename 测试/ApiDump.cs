using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace SwaetTest
{
    /// <summary>
    /// 开发期 API 侦察工具：把 lazer / 第三方插件的真实类型与成员打出来。
    /// 用法：
    ///   SwaetTest.exe api types &lt;关键词&gt;              在已加载的 osu.Game 里按名字搜类型
    ///   SwaetTest.exe api member &lt;类型全名&gt;           打印类型的构造/方法/属性/字段
    ///   SwaetTest.exe api enum &lt;类型全名&gt;             打印枚举值
    ///   SwaetTest.exe api meta &lt;dll路径&gt; [关键词]     纯元数据方式 dump 任意 DLL（不解析依赖）
    /// </summary>
    public static class ApiDump
    {
        public static void Run(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            if (args.Length < 2)
            {
                Console.WriteLine("用法: api types|member|enum|meta ...");
                return;
            }

            switch (args[1])
            {
                case "types":
                    Types(args.Length > 2 ? args[2] : "");
                    return;

                case "member":
                    Member(args[2]);
                    return;

                case "enum":
                    EnumValues(args[2]);
                    return;

                case "meta":
                    Meta(args[2], args.Length > 3 ? args[3] : "");
                    return;

                default:
                    Console.WriteLine("未知子命令 " + args[1]);
                    return;
            }
        }

        private static Assembly gameAssembly => typeof(osu.Game.OsuGame).Assembly;

        /// <summary>osu.Game 里没有就去 osu.Framework 找。</summary>
        private static Type? Resolve(string fullName)
            => gameAssembly.GetType(fullName, false)
               ?? typeof(osu.Framework.Graphics.Drawable).Assembly.GetType(fullName, false)
               ?? Type.GetType(fullName + ", osu.Framework", false);

        private static IEnumerable<Type> AllTypes(Assembly asm)
        {
            try
            {
                return asm.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                return e.Types.Where(t => t != null)!;
            }
        }

        private static void Types(string keyword)
        {
            Console.WriteLine($"### {gameAssembly.GetName().Name} {gameAssembly.GetName().Version} 里名字含 \"{keyword}\" 的类型");
            foreach (var t in AllTypes(gameAssembly).Where(t => t.FullName != null &&
                                                               t.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                                                    .OrderBy(t => t.FullName))
            {
                Console.WriteLine($"  {(t.IsPublic || t.IsNestedPublic ? "public " : "internal")} {(t.IsEnum ? "enum" : t.IsInterface ? "interface" : t.IsAbstract && t.IsSealed ? "static class" : "class")} {t.FullName}");
            }
        }

        private static void Member(string fullName)
        {
            var t = Resolve(fullName);
            if (t == null)
            {
                Console.WriteLine("找不到类型: " + fullName);
                return;
            }

            Console.WriteLine($"### {t.FullName}  (基类 {t.BaseType?.FullName})");

            Console.WriteLine("-- 构造函数 --");
            foreach (var c in t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                Console.WriteLine($"  {(c.IsPublic ? "public" : "protected/private")} .ctor({Params(c.GetParameters())})");

            Console.WriteLine("-- 方法（DeclaredOnly）--");
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                               .Where(m => !m.IsSpecialName)
                               .OrderBy(m => m.Name))
                Console.WriteLine($"  {(m.IsPublic ? "public" : m.IsFamily ? "protected" : "private")} {(m.IsStatic ? "static " : "")}{Pretty(m.ReturnType)} {m.Name}({Params(m.GetParameters())})");

            Console.WriteLine("-- 属性（含非公开）--");
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                Console.WriteLine($"  {Pretty(p.PropertyType)} {p.Name} {{ {(p.CanRead ? "get; " : "")}{(p.CanWrite ? "set; " : "")}}}");

            Console.WriteLine("-- 字段（含非公开）--");
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                Console.WriteLine($"  {(f.IsPublic ? "public" : f.IsFamily ? "protected" : "private")} {(f.IsStatic ? "static " : "")}{Pretty(f.FieldType)} {f.Name}");
        }

        private static void EnumValues(string fullName)
        {
            var t = Resolve(fullName);
            if (t == null || !t.IsEnum)
            {
                Console.WriteLine("不是枚举或找不到: " + fullName);
                return;
            }

            Console.WriteLine($"### {t.FullName}");
            foreach (var n in System.Enum.GetNames(t))
                Console.WriteLine($"  {n} = {Convert.ToInt64(System.Enum.Parse(t, n))}");
        }

        private static string Pretty(Type t)
        {
            if (t.IsGenericType)
                return t.Name[..t.Name.IndexOf('`')] + "<" + string.Join(",", t.GetGenericArguments().Select(Pretty)) + ">";

            return t.Name;
        }

        private static string Params(ParameterInfo[] ps)
            => string.Join(", ", ps.Select(p => Pretty(p.ParameterType) + " " + p.Name + (p.HasDefaultValue ? " = ..." : "")));

        // ==================== 纯元数据 dump（不解析依赖） ====================

        private static void Meta(string path, string keyword)
        {
            if (!File.Exists(path))
            {
                Console.WriteLine("文件不存在: " + path);
                return;
            }

            using var fs = File.OpenRead(path);
            using var pe = new PEReader(fs);
            var md = pe.GetMetadataReader();

            Console.WriteLine($"### {Path.GetFileName(path)}  (含 \"{keyword}\" 的类型与成员)");

            foreach (var handle in md.TypeDefinitions)
            {
                var td = md.GetTypeDefinition(handle);
                string ns = md.GetString(td.Namespace);
                string name = md.GetString(td.Name);
                string full = string.IsNullOrEmpty(ns) ? name : ns + "." + name;

                bool typeHit = full.Contains(keyword, StringComparison.OrdinalIgnoreCase);

                var lines = new List<string>();

                foreach (var mh in td.GetMethods())
                {
                    var m = md.GetMethodDefinition(mh);
                    string mn = md.GetString(m.Name);
                    if (!typeHit && !mn.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                        continue;

                    lines.Add("    method " + mn);
                }

                foreach (var fh in td.GetFields())
                {
                    var f = md.GetFieldDefinition(fh);
                    string fn = md.GetString(f.Name);
                    if (!typeHit && !fn.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                        continue;

                    lines.Add("    field " + fn);
                }

                if (!typeHit && lines.Count == 0)
                    continue;

                Console.WriteLine("  " + full);

                if (typeHit)
                    foreach (var l in lines)
                        Console.WriteLine(l);
                else
                    foreach (var l in lines)
                        Console.WriteLine(l);
            }
        }
    }
}
