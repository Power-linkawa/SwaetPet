// 跑**原版** Sunny（本目录 sunnyAlgorithm.js）处理 charts/ 里那批合成谱面，打印 JSON：
//   [{ file, star, lnRatio, columns }, ...]
// 这是我移植的 C#（SwaetPet/SunnyDiff.cs）的对照基准。
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { calculate } from "./rework/sunnyAlgorithm.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const dir = path.join(here, "charts");

const out = [];

for (const f of fs.readdirSync(dir).filter((x) => x.endsWith(".osu")).sort()) {
    const text = fs.readFileSync(path.join(dir, f), "utf8");

    try {
        const r = calculate(text, 1.0, null, null, {});

        if (Array.isArray(r)) {
            out.push({ file: f, star: r[0], lnRatio: r[1], columns: r[2] });
        } else if (r && typeof r === "object") {
            out.push({ file: f, star: r.star, lnRatio: r.lnRatio, columns: r.columnCount });
        } else {
            out.push({ file: f, error: `unexpected result: ${r}` });
        }
    } catch (e) {
        out.push({ file: f, error: String((e && e.message) || e) });
    }
}

fs.writeFileSync(path.join(here, "sunny_reference.json"), JSON.stringify(out, null, 1), "utf8");
console.log(JSON.stringify(out));
