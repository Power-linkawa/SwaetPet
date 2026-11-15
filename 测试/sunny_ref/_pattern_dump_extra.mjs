// 额外合成谱面（_pattern_extra/*.osu）的**原版计数器**输出 dump —— 和 _pattern_ref.json 同一套格式，
// 作为 C# 移植（SwaetPet\PatternDiff.cs）的第二份对照基准。
//
// 用法：node _pattern_gen_extra.mjs && node _pattern_dump_extra.mjs
//   → 生成 _pattern_extra/*.osu 与 _pattern_ref_extra.json
//   （_pattern_gen_extra.mjs 是这批谱面的生成器，硬约束：同一列同一时刻不许有重叠音符）
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { analyzePatternFromText } from "./counter/js/patterns/service.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const extraDir = path.join(here, "_pattern_extra");

/**
 * 卡片上那排「Jumpstream (50.1%), Handstream (6.1%)」是怎么来的 ——
 * **逐字照抄** `counter/js/app/display.js:309-347 mergeDuplicateClusters()`
 * （display.js 顶层碰 DOM，Node 里 import 不了，所以这里复制一份同样的算法当基准）。
 * 这份和 `_pattern_dump.mjs` 里那份是同一段代码，故意各留一份（那个文件不让改）。
 */
function mergeDuplicateClusters(clusters) {
    const mergedMap = new Map();

    for (const cluster of clusters) {
        const key = cluster.Pattern;

        if (!mergedMap.has(key)) {
            mergedMap.set(key, { Pattern: cluster.Pattern, Amount: 0, BPM: cluster.BPM, SpecificTypes: new Map() });
        }

        const merged = mergedMap.get(key);
        merged.Amount += Number(cluster.Amount) || 0;
        merged.BPM = Math.max(Number(merged.BPM) || 0, Number(cluster.BPM) || 0);

        const specificTypes = Array.isArray(cluster.SpecificTypes) ? cluster.SpecificTypes : [];

        for (const [name, ratio] of specificTypes) {
            const weighted = (Number(ratio) || 0) * (Number(cluster.Amount) || 0);
            merged.SpecificTypes.set(name, (merged.SpecificTypes.get(name) || 0) + weighted);
        }
    }

    return [...mergedMap.values()].map((item) => {
        const total = item.Amount > 0 ? item.Amount : 1;

        const normalizedSpecific = [...item.SpecificTypes.entries()]
            .map(([name, weighted]) => [name, weighted / total])
            .sort((a, b) => b[1] - a[1]);

        return { Pattern: item.Pattern, Amount: item.Amount, BPM: item.BPM, SpecificTypes: normalizedSpecific };
    });
}

if (!fs.existsSync(extraDir)) {
    console.error(`找不到 ${extraDir} —— 先跑：node _pattern_gen_extra.mjs`);
    process.exit(1);
}

const files = fs.readdirSync(extraDir).filter((x) => x.endsWith(".osu")).sort();
const out = [];

for (const name of files) {
    const text = fs.readFileSync(path.join(extraDir, name), "utf8");
    const entry = { dir: "_pattern_extra", file: name };

    try {
        const { report, topFiveClusters } = analyzePatternFromText(text);

        entry.report = {
            Category: report.Category,
            ModeTag: report.ModeTag,
            LNPercent: report.LNPercent,
            HBRowRatio: report.HBRowRatio,
            SVAmount: report.SVAmount,
            Duration: report.Duration,
            Clusters: (report.Clusters ?? []).map((c) => ({
                Pattern: c.Pattern,
                SpecificTypes: (c.SpecificTypes ?? []).map((s) => [s[0], s[1]]),
                Amount: c.Amount,
                BPM: c.BPM,
                Mixed: c.Mixed,
                RatingMultiplier: c.RatingMultiplier,
            })),
        };

        entry.topFive = (topFiveClusters ?? []).map((c) => c.Pattern);

        entry.merged = mergeDuplicateClusters(entry.report.Clusters).map((c) => ({
            Pattern: c.Pattern,
            Amount: c.Amount,
            BPM: c.BPM,
            SpecificTypes: c.SpecificTypes.map((s) => [s[0], s[1]]),
        }));
    } catch (e) {
        entry.error = String(e?.stack || e);
    }

    out.push(entry);
}

const target = path.join(here, "_pattern_ref_extra.json");
fs.writeFileSync(target, JSON.stringify(out, null, 1), "utf8");
console.log(`wrote ${target} (${out.length} charts, ${(fs.statSync(target).size / 1024).toFixed(0)} KB)`);
console.log();

const seenCategories = new Set();
const seenTypes = new Set();
const seenModes = new Set();

for (const e of out) {
    if (e.error) {
        console.log(`${e.file.padEnd(30)} ERROR ${e.error.split("\n")[0]}`);
        continue;
    }

    const r = e.report;
    seenCategories.add(r.Category);
    seenModes.add(r.ModeTag);

    for (const c of r.Clusters)
        for (const [n] of c.SpecificTypes) seenTypes.add(`${c.Pattern}/${n}`);

    console.log(`${e.file.padEnd(30)} Category=${r.Category ?? "-"} ModeTag=${r.ModeTag ?? "-"} `
        + `LN%=${r.LNPercent ?? "-"} HB=${r.HBRowRatio ?? "-"} SV=${r.SVAmount ?? "-"} clusters=${r.Clusters.length}`);

    for (const c of r.Clusters) {
        const types = c.SpecificTypes.map(([n, v]) => `${n} ${(v * 100).toFixed(1)}%`).join(" / ");
        console.log(`    ${String(c.Pattern).padEnd(14)} Amount=${c.Amount.toFixed(1)} BPM=${c.BPM.toFixed(1)} `
            + `Mixed=${c.Mixed}  ${types || "-"}`);
    }
}

console.log();
console.log("覆盖到的 ModeTag：" + [...seenModes].sort().join(", "));
console.log("覆盖到的具体类型：" + [...seenTypes].sort().join(", "));
