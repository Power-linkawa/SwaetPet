using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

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

        private readonly Dictionary<string, SwaetHitMask?> masks = new();

        /// <summary>
        /// 这张立绘的**身体命中网格**（懒加载 + 缓存）。
        ///
        /// 用户 2026-11-21：立绘是 2048 的正方形，人物只占中间一条，
        /// 整块矩形会把透明区也算成「碰到她」，挡住游戏里的按钮。
        /// 这里把 PNG 的 alpha 用 BOX 缩到 96×96，只有人物像素的格子才算数。
        /// </summary>
        public SwaetHitMask? Mask(string name)
        {
            if (masks.TryGetValue(name, out var cached))
                return cached;

            SwaetHitMask? mask = null;

            try
            {
                foreach (string candidate in candidates(name))
                {
                    using var stream = assembly.GetManifestResourceStream(candidate);

                    if (stream == null)
                        continue;

                    using var image = Image.Load<Rgba32>(stream);
                    using var small = image.Clone(ctx => ctx.Resize(SwaetHitMask.DefaultCols,
                                                                    SwaetHitMask.DefaultRows,
                                                                    KnownResamplers.Box));

                    var cells = new bool[SwaetHitMask.DefaultCols * SwaetHitMask.DefaultRows];

                    for (int y = 0; y < SwaetHitMask.DefaultRows; y++)
                    {
                        for (int x = 0; x < SwaetHitMask.DefaultCols; x++)
                            cells[y * SwaetHitMask.DefaultCols + x] = small[x, y].A >= SwaetHitMask.DefaultThreshold;
                    }

                    mask = new SwaetHitMask(SwaetHitMask.DefaultCols, SwaetHitMask.DefaultRows, cells);
                    SwaetLog.Log($"[命中] 立绘 {candidate} 身体格子 {mask.SolidCount}/{cells.Length}");
                    break;
                }
            }
            catch (Exception e)
            {
                SwaetLog.Error(e, $"计算立绘命中网格 {name} 失败");
            }

            if (mask == null)
                SwaetLog.Warn($"命中网格算不出来：{name}（这块会退回整张图）");

            masks[name] = mask;
            return mask;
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

                // 得意叉腰：双手叉腰、身体微前倾（只画适合这个姿势的情绪）
                "plproud_stand", "plproud_talk", "plproud_angry", "plproud_laugh", "plproud_shock",

                // 装乖背手：双手在身后、歪头（只画适合这个姿势的情绪）
                "plcoy_stand", "plcoy_talk", "plcoy_shy", "plcoy_laugh",
            };
        }
    }
}
