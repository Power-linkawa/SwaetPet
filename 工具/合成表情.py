# -*- coding: utf-8 -*-
"""
把生图表情的**五官区域**贴回同一姿势的身体上。

为什么要贴脸而不是整张换：
  生图每张都会把身体/衣褶/腿的位置画得差几像素；整张切换会「抖一下」。
  这里只取脸中心的一块椭圆（含眼睛/眉毛/嘴/脸颊），身体、头发、裙摆全部用 base。
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter


def main() -> None:
    base_path, expr_path, out_path = map(Path, sys.argv[1:4])
    cx, cy, rx, ry = map(float, sys.argv[4:8])
    feather = float(sys.argv[8]) if len(sys.argv) > 8 else 10.0

    base = Image.open(base_path).convert("RGBA")
    expr = Image.open(expr_path).convert("RGBA")

    mask = Image.new("L", base.size, 0)
    ImageDraw.Draw(mask).ellipse((cx - rx, cy - ry, cx + rx, cy + ry), fill=255)
    mask = mask.filter(ImageFilter.GaussianBlur(feather))

    m = np.array(mask).astype(np.float32) / 255.0
    ea = np.array(expr)[:, :, 3].astype(np.float32) / 255.0
    m *= ea

    b = np.array(base).astype(np.float32)
    e = np.array(expr).astype(np.float32)
    out = b.copy()

    for c in range(3):
        out[:, :, c] = b[:, :, c] * (1 - m) + e[:, :, c] * m

    out[:, :, 3] = np.maximum(b[:, :, 3], e[:, :, 3] * m)
    Image.fromarray(np.clip(out, 0, 255).astype(np.uint8), "RGBA").save(out_path)
    print(f"{out_path.name}: 脸 {int(cx)},{int(cy)} r={int(rx)}x{int(ry)}")


if __name__ == "__main__":
    main()
