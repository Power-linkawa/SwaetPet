using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;

namespace SwaetPet
{
    /// <summary>
    /// 从嵌进 DLL 的 Assets 里取立绘。
    ///
    /// 两个踩过的坑（都已实测）：
    /// 1. 不要用 osu.Framework 的 DllResourceStore —— 名字解析和嵌入资源名对不上，Get 永远返回 null；
    /// 2. 不要用 TextureStore/LargeTextureStore 缓存纹理 —— 它返回的是「引用计数纹理」，
    ///    引用一释放再用就会抛 InvalidOperationException，直接让游戏崩掉。
    ///    这里改成直接从 PNG 流创建纹理（不经图集、不参与引用计数），并长期缓存。
    /// </summary>
    public class SwaetTextures
    {
        private readonly Assembly assembly;
        private readonly IRenderer renderer;
        private readonly Dictionary<string, Texture?> cache = new();

        public SwaetTextures(IRenderer renderer)
        {
            this.renderer = renderer;
            assembly = typeof(SwaetTextures).Assembly;
        }

        /// <summary>名字如 "plstand"、"pllaugh"。</summary>
        public Texture? Get(string name)
        {
            if (cache.TryGetValue(name, out var cached))
                return cached;

            Texture? tex = null;

            try
            {
                foreach (string candidate in candidates(name))
                {
                    using var stream = assembly.GetManifestResourceStream(candidate);
                    if (stream == null)
                        continue;

                    tex = Texture.FromStream(renderer, stream);
                    if (tex != null)
                    {
                        SwaetLog.Log($"立绘已加载：{candidate}（{tex.Width}x{tex.Height}）");
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, $"加载立绘 {name} 失败");
            }

            if (tex == null)
                SwaetLog.Error($"找不到立绘：{name}");

            cache[name] = tex;
            return tex;
        }

        private IEnumerable<string> candidates(string name)
        {
            // 嵌入资源名 = RootNamespace + 路径，例如 SwaetPet.Assets.plstand.png
            yield return $"SwaetPet.Assets.{name}.png";
            yield return $"SwaetPet.Assets.{name}";
        }

        public static readonly string[] AllNames = buildAllNames();

        private static string[] buildAllNames()
        {
            return new[]
            {
                "plstand", "plstand_talk", "plsleep", "plwatching", "plgrabbed",
                "plshy", "plsad", "plangry", "pllaugh", "plshock", "plblink_face",
            };
        }
    }
}
