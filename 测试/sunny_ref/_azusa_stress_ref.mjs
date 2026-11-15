// 临时脚本（_azusa_ 前缀）：对 _azusa_stress/*.osu 跑原版 JS 的 Azusa / Daniel，
// 把结果落到 _azusa_stress_ref.json 供 C# 侧交叉验证。
// 用法：node _azusa_stress_ref.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { runAzusaEstimatorFromText } from "./counter/js/estimator/azusaEstimator.js";
import { runDanielEstimatorFromText } from "./counter/js/estimator/danielEstimator.js";

const here = path.dirname(fileURLToPath(import.meta.url));
const dir = path.join(here, "_azusa_stress");

const OPTIONS = {
    speedRate: 1.0, odFlag: null, cvtFlag: null, withGraph: false,
    extendedEstimationRange: false, enableAlwaysShowLNDifficulty: false,
    forceSunnyReferenceHo: true, forceSunnyWindow: true, enableAnalyzeLN: true,
    display6kLevel: true, classicMode: false,
};

const files = fs.readdirSync(dir).filter((f) => f.endsWith(".osu")).sort();
const out = [];

for (const f of files) {
    const text = fs.readFileSync(path.join(dir, f), "utf8");
    const guard = (fn) => { try { return fn(); } catch (e) { return { error: String(e?.message || e) }; } };

    const noHo = guard(() => runAzusaEstimatorFromText(text, { ...OPTIONS, forceSunnyReferenceHo: false }));
    const ho = guard(() => runAzusaEstimatorFromText(text, { ...OPTIONS, forceSunnyReferenceHo: true }));
    const daniel = guard(() => runDanielEstimatorFromText(text, OPTIONS));

    const pack = (r) => (r.error ? r : {
        star: r.star, lnRatio: r.lnRatio, columnCount: r.columnCount,
        estDiff: r.estDiff, numericDifficulty: r.numericDifficulty,
        numericDifficultyHint: r.numericDifficultyHint, rawNumericDifficulty: r.rawNumericDifficulty,
        debug: r.debug == null ? null : {
            primaryNumeric: r.debug.primaryNumeric,
            blendNumeric: r.debug.blendNumeric,
            danielNumeric: r.debug.danielNumeric,
            danielNumericForBlend: r.debug.danielNumericForBlend,
            sunnyNumeric: r.debug.sunnyNumeric,
            notes: r.debug.notes,
            calibratedNumeric: r.debug.calibratedNumeric,
            curveStats: r.debug.curveStats,
            curveGapResidual: r.debug.curveGapResidual,
            outputNumeric: r.debug.outputNumeric,
            postCurveGapResidual: r.debug.postCurveGapResidual,
            finalNumeric: r.debug.finalNumeric,
            blend: r.debug.blend,
            code: r.debug.code,
        },
    });

    out.push({ file: f, azusaNoHo: pack(noHo), azusaHo: pack(ho), daniel: pack(daniel) });
}

const target = path.join(here, "_azusa_stress_ref.json");
fs.writeFileSync(target, JSON.stringify(out, null, 1), "utf8");
console.log(`wrote ${target} (${out.length} charts)`);
for (const e of out) {
    console.log(`${e.file.padEnd(18)} noHO [${e.azusaNoHo?.estDiff}] num=${e.azusaNoHo?.numericDifficulty} | HO [${e.azusaHo?.estDiff}] num=${e.azusaHo?.numericDifficulty} | daniel [${e.daniel?.estDiff}] star=${e.daniel?.star}`);
}
