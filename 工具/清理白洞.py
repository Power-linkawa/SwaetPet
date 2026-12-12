# -*- coding: utf-8 -*-
"""
清掉生成图里「被手臂/身体围住、没有连到外面」的白底洞。

例：双手叉腰时，手肘和腰之间那块白底不是外部背景，泛洪抠图不会碰它；
它会在深色游戏背景上变成一块白三角。这里按姿势手动圈出这些区域，
只把区域里的近白像素清掉，袜子/鞋子/衣服上的白色高光不动。
"""
from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

REGIONS = {
    "proud": [
        (760, 610, 940, 920),    # 左手肘与腰之间
        (1105, 610, 1305, 920),  # 右手肘与腰之间
        (930, 80, 1090, 190),    # 呆毛圈里
    ],
    "coy": [
        (750, 620, 940, 980),    # 左手臂藏到身后
        (1105, 620, 1300, 980),  # 右手臂藏到身后
    ],
}


def main() -> None:
    path = Path(sys.argv[1])
    pose = sys.argv[2]
    regions = REGIONS[pose]

    arr = np.array(Image.open(path).convert("RGBA"))
    rgb = arr[:, :, :3].astype(int)
    alpha = arr[:, :, 3].astype(int)

    near_white = (rgb.min(axis=2) >= 235) & ((rgb.max(axis=2) - rgb.min(axis=2)) <= 12)

    zone = np.zeros(alpha.shape, bool)
    for x0, y0, x1, y1 in regions:
        zone[y0:y1, x0:x1] = True

    kill = near_white & zone & (alpha > 0)
    # 外扩 2px，连白边一起切掉
    kill_img = Image.fromarray((kill * 255).astype(np.uint8), "L").filter(ImageFilter.MaxFilter(5))
    kill = np.array(kill_img) > 128

    arr[kill, 3] = 0
    arr[arr[:, :, 3] == 0, :3] = 0
    Image.fromarray(arr, "RGBA").save(path)
    print(f"{path.name}: 清掉 {int(kill.sum())} px")


if __name__ == "__main__":
    main()
