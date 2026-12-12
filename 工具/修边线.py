# -*- coding: utf-8 -*-
"""把轮廓外残留的白边并进那条深色轮廓线（不是拿肤色糊，是让线连续），再把只属于外轮廓的线加粗 1px。

用户 2026-12-12：「腿中间的白边还是没扣干净，你只是用不同颜色填充了」「图片有毛边」。
原因：模型原图在深色线外还有一圈 1~2px 的白边；抠图羽化后它变成半透明白，
在深色底上看就是一圈白点。这里：
  1. 只处理「贴着透明区 2px 以内」的边缘带；
  2. 把这圈颜色换成 4px 内最近的深色线颜色（线就接上了，白点不再出现）；
  3. 只在外轮廓上把线加粗 1px，盖掉夹在线与衣服之间的白缝。
⚠️ 加粗必须限定在轮廓附近，否则眼睛 / 眉毛也会变粗（真机踩过）。
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter


def _propagate(seed: np.ndarray, color: np.ndarray, steps: int = 4) -> tuple[np.ndarray, np.ndarray]:
    known = seed.copy()
    for _ in range(steps):
        acc = np.zeros_like(color)
        cnt = np.zeros(known.shape, np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1)):
            shifted = np.roll(np.roll(color, dy, axis=0), dx, axis=1)
            kmask = np.roll(np.roll(known, dy, axis=0), dx, axis=1)
            acc += shifted * kmask[..., None]
            cnt += kmask
        fill = (~known) & (cnt > 0)
        if not fill.any():
            break
        color[fill] = acc[fill] / cnt[fill][:, None]
        known |= fill
    return color, known


def clean(path: Path) -> None:
    im = Image.open(path).convert("RGBA")
    arr = np.array(im).astype(np.float32)
    a = arr[:, :, 3] / 255.0
    color = arr[:, :, :3]
    L = (color[:, :, 0] * 299 + color[:, :, 1] * 587 + color[:, :, 2] * 114) / 1000.0

    # 1) edge band = alpha 0 外扩 2px
    bg = (a < 0.12).astype(np.uint8) * 255
    band = (np.array(Image.fromarray(bg, "L").filter(ImageFilter.MaxFilter(5))) > 128) & (a > 0)

    # 2) pull the nearby dark outline colour into the band
    dark = (L < 150) & (a > 0.2)
    dark_color, known = _propagate(dark, color.copy(), 4)
    use = band & known
    color[use] = dark_color[use]

    # 3) thicken only the outer silhouette line by 1px
    dark = (L < 150) & (a > 0.3)
    grown = np.array(Image.fromarray((dark * 255).astype(np.uint8), "L").filter(ImageFilter.MaxFilter(3))) > 128
    edge_bg = (a < 0.2).astype(np.uint8) * 255
    near_edge = np.array(Image.fromarray(edge_bg, "L").filter(ImageFilter.MaxFilter(7))) > 128
    ring = grown & ~dark & (a > 0.3) & near_edge
    ring_color, ring_known = _propagate(dark, color.copy(), 3)
    fill = ring & ring_known
    color[fill] = ring_color[fill]

    arr[:, :, :3] = color
    out = np.clip(arr, 0, 255).astype(np.uint8)
    out[out[:, :, 3] == 0] = 0
    Image.fromarray(out, "RGBA").save(path)
    print(f"{path.name}: 边缘接 {int(use.sum())} px，轮廓加粗 {int(fill.sum())} px")


if __name__ == "__main__":
    for p in sys.argv[1:]:
        clean(Path(p))
