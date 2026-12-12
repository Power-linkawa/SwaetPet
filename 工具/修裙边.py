# -*- coding: utf-8 -*-
"""
把裙子上不均匀的白 / 灰色块、以及裙面里的小透明洞补成裙子本身的棕色。

用户 2026-12-12：「裙边不均匀的色块补成和裙子一样的颜色」。
做法：
  1. 在裙子区域里找**裙摆本体**的棕色连通块（手 / 手臂 / 腿不在里面）；
  2. 逐行取这个连通块的左右边界，只补它内部的白块 / 灰块 / 透明洞；
  3. 颜色用洞左右最近的棕色插值，不是整行拉平。
"""
from __future__ import annotations

import sys
from collections import deque
from pathlib import Path

import numpy as np
from PIL import Image

REGIONS = {
    "proud": (660, 970, 1170, 1170),
    "coy": (790, 970, 1115, 1170),
}


def main() -> None:
    path = Path(sys.argv[1])
    pose = sys.argv[2]
    x0, y0, x1, y1 = REGIONS[pose]

    arr = np.array(Image.open(path).convert("RGBA")).astype(int)
    rgb = arr[:, :, :3]
    alpha = arr[:, :, 3]

    h, w = alpha.shape
    zone = np.zeros((h, w), bool)
    zone[y0:y1, x0:x1] = True

    brown = zone & (alpha > 100) \
            & (rgb[:, :, 0] > rgb[:, :, 1]) & (rgb[:, :, 1] >= rgb[:, :, 2]) \
            & (rgb[:, :, 0] - rgb[:, :, 2] > 12) & (rgb[:, :, 0] > 50)

    # 找包含裙摆中心（约 900,1050）的那一块棕色；找不到就取最大块
    seen = np.zeros_like(brown)
    best = None
    best_len = 0

    ys, xs = np.where(brown)

    for sy, sx in zip(ys[::5], xs[::5]):
        if seen[sy, sx]:
            continue

        q = deque([(sy, sx)])
        seen[sy, sx] = True
        pts = []

        while q:
            y, x = q.popleft()
            pts.append((y, x))

            for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                ny, nx = y + dy, x + dx

                if 0 <= ny < h and 0 <= nx < w and brown[ny, nx] and not seen[ny, nx]:
                    seen[ny, nx] = True
                    q.append((ny, nx))

        if len(pts) > best_len:
            best_len = len(pts)
            best = pts

    if not best:
        print(f"{path.name}: 没找到裙摆，跳过")
        return

    skirt = np.zeros_like(brown)
    for y, x in best:
        skirt[y, x] = True

    fixed = 0

    for y in range(y0, y1):
        xs_row = np.where(skirt[y, x0:x1])[0]

        if len(xs_row) < 20:
            continue

        left = x0 + int(xs_row[0])
        right = x0 + int(xs_row[-1])

        # 这一行裙面里的棕色位置（只有裙摆，不含手）
        solid = [x0 + int(v) for v in xs_row]

        for x in range(left + 1, right):
            if skirt[y, x] and alpha[y, x] > 128:
                continue

            # 找左右最近的棕色
            lb = None
            rb = None

            for sx in solid:
                if sx < x:
                    lb = sx
                elif sx > x:
                    rb = sx
                    break

            if lb is None or rb is None:
                continue

            t = (x - lb) / max(1, rb - lb)
            col = rgb[y, lb].astype(float) * (1 - t) + rgb[y, rb].astype(float) * t
            rgb[y, x] = np.clip(col, 0, 255)
            alpha[y, x] = 255
            fixed += 1

    # 裙摆边缘的白丝：只向外补 4px，且只补不透明白，不往背景里扩
    for _ in range(4):
        grew = 0

        for y in range(y0, min(y1, 1165)):
            xs_row = np.where(skirt[y, x0:x1])[0]

            if len(xs_row) < 20:
                continue

            left = x0 + int(xs_row[0])
            right = x0 + int(xs_row[-1])

            for x in range(max(x0, left - 5), min(x1, right + 6)):
                if skirt[y, x] or alpha[y, x] < 128:
                    continue

                if not (rgb[y, x].min() >= 210 and rgb[y, x].max() - rgb[y, x].min() <= 40) \
                   and not (70 <= rgb[y, x].min() <= 220 and rgb[y, x].max() - rgb[y, x].min() <= 26):
                    continue

                nb = []

                for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    ny, nx = y + dy, x + dx

                    if skirt[ny, nx]:
                        nb.append(rgb[ny, nx])

                if not nb:
                    continue

                col = np.mean(np.array(nb, dtype=float), axis=0)
                rgb[y, x] = np.clip(col, 0, 255)
                alpha[y, x] = 255
                skirt[y, x] = True
                fixed += 1
                grew += 1

        if grew == 0:
            break

    arr[:, :, :3] = rgb
    arr[:, :, 3] = alpha
    Image.fromarray(arr.astype(np.uint8), "RGBA").save(path)
    print(f"{path.name}: 裙面补色 {fixed} px")


if __name__ == "__main__":
    main()
