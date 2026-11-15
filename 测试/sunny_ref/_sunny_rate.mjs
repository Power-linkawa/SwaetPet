// 跑**原版** Sunny 在**带 mod** 的口径下（rate / OD 换算）处理 charts/ 那批合成谱面，打印 JSON。
//
// 为什么要它：用户 2026-10-03 第 3 条要求「加了 mod 打图，rework 要基于加完 mod 的地图数据」。
// 我们的 C# 移植件把 mod 拆成两件事喂给算法：
//   • `speedRate`（DT/NC=1.5、HT/DC=0.75，或 lazer 的 settings.speed_change）
//   • `odFlag` 换算后的 OD（HR → 6.462+0.715×OD，EZ → -20.761+2.566×OD，DA → 指定值）
// 这个脚本按**计数器原版**的写法算出基准，这样 C# 那边就能逐位对照。
//
// 用法：node _sunny_rate.mjs > _sunny_rate_ref.json
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { calculate } from "./rework/sunnyAlgorithm.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const dir = path.join(here, "charts");

const cases = [
    { name: "nm", rate: 1.0, odFlag: null },
    { name: "dt", rate: 1.5, odFlag: null },
    { name: "ht", rate: 0.75, odFlag: null },
    { name: "hr", rate: 1.0, odFlag: "HR" },
    { name: "ez", rate: 1.0, odFlag: "EZ" },
    { name: "hrdt", rate: 1.5, odFlag: "HR" },
];

const out = {};

for (const f of fs.readdirSync(dir).filter((x) => x.endsWith(".osu")).sort()) {
    const text = fs.readFileSync(path.join(dir, f), "utf8");
    const row = {};

    for (const c of cases) {
        try {
            const r = calculate(text, c.rate, c.odFlag, null, {});

            if (Array.isArray(r)) {
                row[c.name] = { star: r[0], lnRatio: r[1], columns: r[2] };
            } else if (r && typeof r === "object") {
                row[c.name] = { star: r.star, lnRatio: r.lnRatio, columns: r.columnCount };
            } else {
                row[c.name] = { error: `unexpected result: ${r}` };
            }
        } catch (e) {
            row[c.name] = { error: String(e && e.message ? e.message : e) };
        }
    }

    out[f] = row;
}

process.stdout.write(JSON.stringify(out, null, 2) + "\n");
