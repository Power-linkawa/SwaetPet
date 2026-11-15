// 把**原版计数器**的键型分析（js/patterns/* + parser/patternOsuParser.js）在这批谱面上的
// 完整输出 dump 成 JSON —— 这是 C# 移植（SwaetPet\PatternDiff.cs）的对照基准。
//
// 用法：node _pattern_dump.mjs   →  写 _pattern_ref.json 并打印可读摘要
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { analyzePatternFromText } from "./counter/js/patterns/service.js";

const here = path.dirname(fileURLToPath(import.meta.url));

/**
 * 卡片上那排「Jumpstream (50.1%), Handstream (6.1%)」是怎么来的 ——
 * **逐字照抄** `counter/js/app/display.js:309-347 mergeDuplicateClusters()`
 * （display.js 顶层碰 DOM，Node 里 import 不了，所以这里复制一份同样的算法当基准）。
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

const files = [];
for (const sub of ["charts", "real"]) {
    const dir = path.join(here, sub);
    if (!fs.existsSync(dir)) continue;
    for (const f of fs.readdirSync(dir).filter((x) => x.endsWith(".osu")).sort())
        files.push({ dir: sub, name: f, full: path.join(dir, f) });
}

const out = [];

for (const f of files) {
    const text = fs.readFileSync(f.full, "utf8");
    const entry = { dir: f.dir, file: f.name };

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

        // 卡片视图（合并同名 cluster + 归一化百分比 + 按占比排序）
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

const target = path.join(here, "_pattern_ref.json");
fs.writeFileSync(target, JSON.stringify(out, null, 1), "utf8");
console.log(`wrote ${target} (${out.length} charts, ${(fs.statSync(target).size / 1024).toFixed(0)} KB)`);
console.log();

for (const e of out) {
    if (e.error) {
        console.log(`${(e.dir + "/" + e.file).padEnd(44)} ERROR ${e.error.split("\n")[0]}`);
        continue;
    }

    const r = e.report;
    console.log(`${(e.dir + "/" + e.file).padEnd(44)} Category=${r.Category ?? "-"} ModeTag=${r.ModeTag ?? "-"} `
        + `LN%=${r.LNPercent ?? "-"} HB=${r.HBRowRatio ?? "-"} SV=${r.SVAmount ?? "-"}`);

    for (const c of r.Clusters) {
        const types = c.SpecificTypes.map(([n, v]) => `${n} ${typeof v === "number" ? v.toFixed(1) : v}%`).join(" / ");
        console.log(`    ${String(c.Pattern).padEnd(16)} Amount=${typeof c.Amount === "number" ? c.Amount.toFixed(1) : c.Amount} `
            + `BPM=${typeof c.BPM === "number" ? c.BPM.toFixed(1) : c.BPM} Mixed=${c.Mixed}  ${types}`);
    }

    console.log("    ── 卡片视图（合并后）──");

    for (const c of e.merged) {
        const types = c.SpecificTypes.map(([n, v]) => `${n} (${(v * 100).toFixed(1)}%)`).join("、");
        console.log(`    ${String(c.Pattern).padEnd(16)} Amount=${c.Amount.toFixed(1)} BPM=${c.BPM.toFixed(1)}  ${types || "-"}`);
    }
}
