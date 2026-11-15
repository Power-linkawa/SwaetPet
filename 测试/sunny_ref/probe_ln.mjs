import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { calculate } from "./rework/sunnyAlgorithm.js";
import { calculateLN } from "./rework/sunnyWindowAlgorithm.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const dir = path.join(here, "charts");

console.log("文件                     LN窗口star   Sunny+HO star   Sunny star   lnRatio");
for (const f of fs.readdirSync(dir).filter(x => x.endsWith(".osu")).sort()) {
    const text = fs.readFileSync(path.join(dir, f), "utf8");
    let a = "err", b = "err", c = "err", r = "";
    try { const v = calculateLN(text, 1.0, null, null, {}); a = (v && v.star !== undefined ? v.star : JSON.stringify(v)); } catch (e) { a = "err:" + e.message; }
    try { const v = calculate(text, 1.0, null, "HO", {}); b = v[0]; r = v[1]; } catch (e) { b = "err:" + e.message; }
    try { const v = calculate(text, 1.0, null, null, {}); c = v[0]; } catch (e) { c = "err:" + e.message; }
    const fmt = (x) => typeof x === "number" ? x.toFixed(4) : String(x).slice(0, 24);
    console.log(`${f.padEnd(24)} ${fmt(a).padStart(11)} ${fmt(b).padStart(15)} ${fmt(c).padStart(12)}   ${typeof r === "number" ? r.toFixed(3) : ""}`);
}
