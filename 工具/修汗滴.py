# -*- coding: utf-8 -*-
"""
把生图里被画成黄色的汗滴发卡换成原图 `plstand.png` 的**蓝色汗滴**。

为什么不再用调色：
  黄色汗滴压在黄头发上，按颜色泛洪很容易吃到头发高光，边缘出现白三角。
  这里直接：
    1. 从原图裁出真正的蓝色汗滴（含白高光）；
    2. 在目标图里只清掉「高饱和黄」的旧汗滴（头发 B 更高，不会被清）；
    3. 按目标汗滴的核心 bbox 缩放 / 旋转后贴回去。
"""
from __future__ import annotations

import sys
from collections import deque
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

SRC = Path(__file__).resolve().parent.parent / "SwaetPet" / "Assets" / "plstand.png"
SRC_BOX = (795, 262, 862, 382)

TARGETS = {
    "proud": (846, 246, 938, 382, 0, 1.30, 155),       # bbox + 旋转角 + 缩放 + 清旧汗滴的 B 上限
    "coy": (866, 205, 962, 348, 18, 1.60, 170),
}


def largest_yellow_drop(rgb: np.ndarray, alpha: np.ndarray, box: tuple[int, int, int, int]):
    x0, y0, x1, y1 = box
    zone = np.zeros(alpha.shape, bool)
    zone[y0:y1, x0:x1] = True

    core = zone & (alpha > 128) & (rgb[:, :, 2] < 120) \
           & (rgb[:, :, 0] - rgb[:, :, 2] > 130) & (rgb[:, :, 1] - rgb[:, :, 2] > 90)

    seen = np.zeros_like(core)
    best: list[tuple[int, int]] = []
    ys, xs = np.where(core)

    for sy, sx in zip(ys[::3], xs[::3]):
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

                if 0 <= ny < core.shape[0] and 0 <= nx < core.shape[1] and core[ny, nx] and not seen[ny, nx]:
                    seen[ny, nx] = True
                    q.append((ny, nx))

        if len(pts) > len(best):
            best = pts

    return best


def drop_sprite() -> Image.Image:
    """从原图裁出**只有蓝汗滴**的 RGBA（源 crop 里夹着的头发会被 alpha 去掉）。"""
    raw = Image.open(SRC).convert("RGBA").crop(SRC_BOX)
    arr = np.array(raw).astype(int)
    rgb = arr[:, :, :3]
    alpha = arr[:, :, 3]

    blue = (alpha > 40) & (rgb[:, :, 2] > rgb[:, :, 0] + 6) & (rgb[:, :, 2] > 130)

    # 最大连通域
    seen = np.zeros_like(blue)
    best: list[tuple[int, int]] = []
    ys, xs = np.where(blue)

    for sy, sx in zip(ys[::2], xs[::2]):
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

                if 0 <= ny < blue.shape[0] and 0 <= nx < blue.shape[1] and blue[ny, nx] and not seen[ny, nx]:
                    seen[ny, nx] = True
                    q.append((ny, nx))

        if len(pts) > len(best):
            best = pts

    if not best:
        return raw

    solid = np.zeros_like(blue)
    for y, x in best:
        solid[y, x] = True

    # 填掉汗滴内部的白高光（从 crop 边界泛洪，没淹到的就是洞）
    outside = np.zeros_like(solid)
    q = deque()

    for y in range(solid.shape[0]):
        for x in (0, solid.shape[1] - 1):
            if not solid[y, x] and not outside[y, x]:
                outside[y, x] = True
                q.append((y, x))

    for x in range(solid.shape[1]):
        for y in (0, solid.shape[0] - 1):
            if not solid[y, x] and not outside[y, x]:
                outside[y, x] = True
                q.append((y, x))

    while q:
        y, x = q.popleft()

        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            ny, nx = y + dy, x + dx

            if 0 <= ny < solid.shape[0] and 0 <= nx < solid.shape[1] \
               and not solid[ny, nx] and not outside[ny, nx]:
                outside[ny, nx] = True
                q.append((ny, nx))

    mask = solid | (~solid & ~outside)
    mask_img = Image.fromarray((mask * 255).astype(np.uint8), "L")
    mask_img = mask_img.filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.GaussianBlur(1.0))

    raw.putalpha(mask_img)
    return raw


def main() -> None:
    path = Path(sys.argv[1])
    pose = sys.argv[2]
    x0, y0, x1, y1, angle, scale_factor, b_limit = TARGETS[pose]

    src = Image.open(SRC).convert("RGBA").crop(SRC_BOX)
    arr = np.array(Image.open(path).convert("RGBA")).astype(int)
    rgb = arr[:, :, :3]
    alpha = arr[:, :, 3]

    # 装乖的头是歪的：旧汗滴和黄发混在一起，按颜色清容易吃到头发。
    # 直接用「干净的原图蓝滴」放大盖住旧黄滴（不挖头发、不补色）。
    if pose == "coy":
        src = drop_sprite()
        target_h = 145
        scale = target_h / src.height
        new = src.resize((max(1, int(src.width * scale)), target_h), Image.LANCZOS)
        new = new.rotate(18, expand=True, resample=Image.BICUBIC)

        px = 912 - new.width // 2
        py = 272 - new.height // 2

        # 蓝滴盖不到的旧黄尖：用旁边头发色补掉（只补这一小块，不做整圈）
        hair_zone = np.zeros(arr.shape[:2], bool)
        hair_zone[150:195, 930:995] = True
        hair_px = hair_zone & (arr[:, :, 3] > 128) & (arr[:, :, 2] > 120)
        hair_col = np.median(arr[hair_px][:, :3], axis=0).astype(int) if hair_px.any() else np.array([240, 205, 120])

        ex = np.zeros(arr.shape[:2], bool)
        ex[180:245, 920:975] = True
        yellow_tip = ex & (arr[:, :, 2] < 205) & (arr[:, :, 0] - arr[:, :, 2] > 30) & (arr[:, :, 1] - arr[:, :, 2] > 18)
        arr[yellow_tip, :3] = hair_col
        arr[yellow_tip, 3] = 255

        Image.fromarray(arr.astype(np.uint8), "RGBA").save(path)

        base = Image.open(path).convert("RGBA")
        base.alpha_composite(new, (px, py))
        base.save(path)
        print(f"{path.name}: 装乖汗滴盖蓝滴 {new.size}")
        return

    best = largest_yellow_drop(rgb, alpha, (x0, y0, x1, y1))

    if not best:
        print(f"{path.name}: 没找到黄色汗滴，跳过")
        return

    # 只清「高饱和黄」的旧汗滴 + 外圈 2px；头发 B 更高，不会被清
    ys = [p[0] for p in best]
    xs = [p[1] for p in best]
    bx0, bx1 = min(xs) - 6, max(xs) + 6
    by0, by1 = min(ys) - 6, max(ys) + 6

    zone = np.zeros(alpha.shape, bool)
    zone[max(0, by0):by1, max(0, bx0):bx1] = True

    old = zone & (alpha > 0) & (rgb[:, :, 2] < b_limit) \
          & (rgb[:, :, 0] - rgb[:, :, 2] > 45) & (rgb[:, :, 1] - rgb[:, :, 2] > 25)

    arr[old, 3] = 0
    arr[old, :3] = 0
    Image.fromarray(arr.astype(np.uint8), "RGBA").save(path)

    # 原图汗滴按目标核心的高度缩放，贴到核心中心
    target_h = int((max(ys) - min(ys)) * scale_factor)
    scale = target_h / src.height
    new = src.resize((max(1, int(src.width * scale)), target_h), Image.LANCZOS)

    if angle:
        new = new.rotate(angle, expand=True, resample=Image.BICUBIC)

    cx = (min(xs) + max(xs)) // 2
    cy = (min(ys) + max(ys)) // 2

    base = Image.open(path).convert("RGBA")
    base.alpha_composite(new, (cx - new.width // 2, cy - new.height // 2))
    base.save(path)
    print(f"{path.name}: 旧汗滴 {int(old.sum())} px → 蓝色汗滴 {new.size}")


if __name__ == "__main__":
    main()
