# -*- coding: utf-8 -*-
"""Matte v7: cut only *thin* bright rim near the background, keep thick white cloth."""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

CANVAS = 2048
TARGET_H = 1770
CENTER_X = 1022
BOTTOM_Y = 1874


def background_mask(rgb: Image.Image) -> np.ndarray:
    a = np.array(rgb).astype(np.int16)
    mn = a.min(axis=2)
    mx = a.max(axis=2)
    near_white = (mn >= 232) & ((mx - mn) <= 22)
    cand = np.where(near_white, 0, 255).astype(np.uint8)
    img = Image.fromarray(cand, "L").copy()
    w, h = img.size
    for s in [(0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1)]:
        if img.getpixel(s) == 0:
            ImageDraw.floodfill(img, s, 128)
    return np.array(img) != 128


def matte(path: Path, radius: int = 3) -> Image.Image:
    rgb = Image.open(path).convert("RGB")
    fg = background_mask(rgb)

    arr = np.array(rgb).astype(np.int32)
    mn = arr.min(axis=2)
    mx = arr.max(axis=2)
    bright = (mn >= 185) & ((mx - mn) <= 40)
    b_img = Image.fromarray((bright * 255).astype(np.uint8), "L")
    # thick bright areas (white socks, big highlights) survive a 5px opening
    opened = np.array(b_img.filter(ImageFilter.MinFilter(5)).filter(ImageFilter.MaxFilter(5))) > 128
    thin = bright & ~opened

    bg_img = Image.fromarray(((~fg) * 255).astype(np.uint8), "L")
    near = np.array(bg_img.filter(ImageFilter.MaxFilter(radius * 2 + 1))) > 128
    fg = fg & ~(thin & near)

    # close 1px notches
    fg_img = Image.fromarray((fg * 255).astype(np.uint8), "L")
    fg = np.array(fg_img.filter(ImageFilter.MaxFilter(3)).filter(ImageFilter.MinFilter(3))) > 128

    alpha = Image.fromarray((fg * 255).astype(np.uint8), "L").filter(ImageFilter.GaussianBlur(0.8))
    a = np.array(alpha).astype(np.float32) / 255.0
    a = np.clip((a - 0.2) / 0.6, 0, 1)

    color = np.array(rgb).astype(np.float32)
    known = a > 0.99
    L = (color[:, :, 0] * 299 + color[:, :, 1] * 587 + color[:, :, 2] * 114) / 1000.0
    dark = known & (L < 150)
    for _ in range(5):
        acc = np.zeros_like(color)
        cnt = np.zeros(known.shape, np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1)):
            shifted = np.roll(np.roll(color, dy, axis=0), dx, axis=1)
            kmask = np.roll(np.roll(known, dy, axis=0), dx, axis=1)
            acc += shifted * kmask[..., None]
            cnt += kmask
        fill = (~known) & (a > 0) & (cnt > 0)
        if not fill.any():
            break
        color[fill] = acc[fill] / cnt[fill][:, None]
        known |= fill

    # if a dark outline is within 3px of the edge, use it (keeps the line continuous)
    dark_img = np.where(dark | (known & (L < 150)), 255, 0).astype(np.uint8)
    dark_near = np.array(Image.fromarray(dark_img, "L").filter(ImageFilter.MaxFilter(7))) > 128
    edge = (a > 0) & (a < 0.99)
    use_dark = edge & dark_near
    dark_colors = np.where((L < 150)[..., None], color, 0)
    # average the nearby dark colour (only where dark_near)
    weight = Image.fromarray(((dark_near & (L < 150)) * 255).astype(np.uint8), "L").filter(ImageFilter.GaussianBlur(2.0))
    w = np.array(weight).astype(np.float32) / 255.0
    col_acc = np.zeros_like(color)
    for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
        col_acc += np.roll(np.roll(dark_colors, dy, axis=0), dx, axis=1)
    col_acc /= 4
    color[use_dark] = np.where(w[use_dark][:, None] > 0.02, col_acc[use_dark], color[use_dark])

    out = np.dstack([np.clip(color, 0, 255).astype(np.uint8), (a * 255).astype(np.uint8)])
    out[a <= 0] = 0
    return Image.fromarray(out, "RGBA")


def largest_bbox(rgba: Image.Image) -> tuple[int, int, int, int]:
    al = np.array(rgba)[:, :, 3]
    small = np.array(Image.fromarray(al).resize((256, 256), Image.LANCZOS)) > 128
    ys, xs = np.where(small)
    return int(xs.min()) * 8, int(ys.min()) * 8, int(xs.max()) * 8 + 7, int(ys.max()) * 8 + 7


def place(rgba: Image.Image, height: int = TARGET_H) -> Image.Image:
    x0, y0, x1, y1 = largest_bbox(rgba)
    crop = rgba.crop((x0, y0, x1 + 1, y1 + 1))
    scale = height / crop.height
    arr = np.array(crop).astype(np.float32) / 255.0
    pre = np.dstack([arr[:, :, :3] * arr[:, :, 3:4], arr[:, :, 3]])
    pim = Image.fromarray((np.clip(pre, 0, 1) * 255).astype(np.uint8), "RGBA")
    pim = pim.resize((max(1, int(crop.width * scale)), height), Image.LANCZOS)
    pre = np.array(pim).astype(np.float32) / 255.0
    al = pre[:, :, 3:4]
    rgb = np.where(al > 0, pre[:, :, :3] / np.maximum(al, 1e-4), 0)
    res = np.dstack([np.clip(rgb, 0, 1) * 255, al * 255]).astype(np.uint8)
    crop = Image.fromarray(res, "RGBA")
    canvas = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    canvas.alpha_composite(crop, (CENTER_X - crop.width // 2, BOTTOM_Y - height))
    fin = np.array(canvas).astype(np.float32)
    a = fin[:, :, 3] / 255.0
    color = fin[:, :, :3].copy()
    L = (color[:, :, 0] * 299 + color[:, :, 1] * 587 + color[:, :, 2] * 114) / 1000.0
    sat = color.max(axis=2) - color.min(axis=2)
    # final specks: any near-white AA pixel left touching the outside gets cut
    for _ in range(2):
        bg = (a < 0.08).astype(np.uint8) * 255
        near = np.array(Image.fromarray(bg, "L").filter(ImageFilter.MaxFilter(3))) > 128
        kill = (a > 0) & near & (L >= 200) & (sat <= 45)
        if not kill.any():
            break
        a[kill] = 0
    a_img = Image.fromarray((a * 255).astype(np.uint8), "L").filter(ImageFilter.GaussianBlur(0.4))
    a = np.array(a_img).astype(np.float32) / 255.0
    a = np.clip((a - 0.2) / 0.6, 0, 1)
    known = a > 0.99
    for _ in range(5):
        acc = np.zeros_like(color)
        cnt = np.zeros(known.shape, np.float32)
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1)):
            shifted = np.roll(np.roll(color, dy, axis=0), dx, axis=1)
            kmask = np.roll(np.roll(known, dy, axis=0), dx, axis=1)
            acc += shifted * kmask[..., None]
            cnt += kmask
        fill = (~known) & (a > 0) & (cnt > 0)
        if not fill.any():
            break
        color[fill] = acc[fill] / cnt[fill][:, None]
        known |= fill
    fin[:, :, :3] = color
    fin[a <= 0] = 0
    return Image.fromarray(np.clip(fin, 0, 255).astype(np.uint8), "RGBA")


def main() -> None:
    src = Path(sys.argv[1])
    dst = Path(sys.argv[2])
    radius = int(sys.argv[3]) if len(sys.argv) > 3 else 3
    out = place(matte(src, radius))
    out.save(dst)
    print(f"{dst}: bbox={out.getbbox()}")


if __name__ == "__main__":
    main()
