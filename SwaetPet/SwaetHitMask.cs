using System;

namespace SwaetPet
{
    /// <summary>
    /// 立绘的**身体命中网格**。
    ///
    /// 为什么需要（用户 2026-11-21）：「自由立绘的鼠标识别体积缩小至她的身体，现在透明框挡到按其他东西了」。
    /// 立绘是一张 2048×2048 的 PNG，人物只占中间约四分之一，但旧的鼠标判定用的是**整张图**的矩形 ——
    /// 透明的地方也算「碰到她」，于是挡住了游戏里的按钮 / 滑条 / 选歌。
    ///
    /// 这里把 PNG 的 alpha 缩成 <see cref="DefaultCols"/>×<see cref="DefaultRows"/> 的网格：
    /// 只有真有人物像素的格子才算碰到她。96×96 在 2048 图上约 21px 一格，边缘误差远小于旧的整块透明区。
    ///
    /// ⚠️ 这张表是**贴图坐标**（0~1，左上角原点），和翻转 / 旋转无关：
    ///    调用方先用 <c>Drawable.ToLocalSpace()</c> 把屏幕坐标换成立绘图坐标，翻转已经被它算进去了。
    /// </summary>
    public sealed class SwaetHitMask
    {
        public const int DefaultCols = 96;
        public const int DefaultRows = 96;

        /// <summary>缩图后 alpha 达到这个值才算“有人物”。16 能保住发丝，又不会把半透明阴影算进来。</summary>
        public const byte DefaultThreshold = 16;

        public int Cols { get; }
        public int Rows { get; }

        private readonly bool[] cells;

        public SwaetHitMask(int cols, int rows, bool[] cells)
        {
            if (cols <= 0)
                throw new ArgumentOutOfRangeException(nameof(cols));

            if (rows <= 0)
                throw new ArgumentOutOfRangeException(nameof(rows));

            if (cells == null || cells.Length != cols * rows)
                throw new ArgumentException("cells 长度必须等于 cols × rows", nameof(cells));

            Cols = cols;
            Rows = rows;
            this.cells = cells;
        }

        /// <summary>贴图坐标 (u, v) 是否落在人物身上。超出 0~1 一律不算。</summary>
        public bool Hit(double u, double v)
        {
            if (double.IsNaN(u) || double.IsNaN(v) || u < 0 || u > 1 || v < 0 || v > 1)
                return false;

            int x = Math.Clamp((int)(u * Cols), 0, Cols - 1);
            int y = Math.Clamp((int)(v * Rows), 0, Rows - 1);

            return cells[y * Cols + x];
        }

        public bool this[int x, int y] => x >= 0 && y >= 0 && x < Cols && y < Rows && cells[y * Cols + x];

        public int SolidCount
        {
            get
            {
                int n = 0;

                foreach (bool b in cells)
                {
                    if (b)
                        n++;
                }

                return n;
            }
        }

        /// <summary>
        /// 按原图 alpha 采样构造（主要给测试 / 离线脚本用）。
        /// 每格采 5 个点（中心 + 四角内缩），任意一点达到阈值就算有身体 —— 细发丝不会被漏掉。
        /// </summary>
        public static SwaetHitMask FromAlpha(int cols, int rows, int width, int height,
                                             Func<int, int, byte> alpha, byte threshold = DefaultThreshold)
        {
            if (cols <= 0 || rows <= 0)
                throw new ArgumentOutOfRangeException(nameof(cols));

            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width));

            if (alpha == null)
                throw new ArgumentNullException(nameof(alpha));

            var cells = new bool[cols * rows];

            for (int y = 0; y < rows; y++)
            {
                for (int x = 0; x < cols; x++)
                {
                    // 格子中心 + 四个 1/4 点（都换算到像素坐标）
                    double cx = (x + 0.5) * width / cols;
                    double cy = (y + 0.5) * height / rows;

                    bool solid = sample(cx, cy)
                                 || sample((x + 0.25) * width / cols, (y + 0.25) * height / rows)
                                 || sample((x + 0.75) * width / cols, (y + 0.25) * height / rows)
                                 || sample((x + 0.25) * width / cols, (y + 0.75) * height / rows)
                                 || sample((x + 0.75) * width / cols, (y + 0.75) * height / rows);

                    cells[y * cols + x] = solid;

                    bool sample(double px, double py)
                    {
                        int ix = Math.Clamp((int)px, 0, width - 1);
                        int iy = Math.Clamp((int)py, 0, height - 1);
                        return alpha(ix, iy) >= threshold;
                    }
                }
            }

            return new SwaetHitMask(cols, rows, cells);
        }
    }
}
