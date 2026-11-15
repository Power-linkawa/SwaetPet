// 临时脚本（_azusa_ 前缀）：把 Azusa 的 **中间量**（debug 字段）导出来，用于逐段对照 C# 移植。
//
// 不改、不覆盖 ref_dump.json —— 输出到单独文件名 _azusa_debug_ref.json。
// 同时把 forceSunnyReferenceHo = true / false 两条分支都跑一遍（计数器默认走 true）。
//
// 用法：node _azusa_debug_ref.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { runAzusaEstimatorFromText } from "./counter/js/estimator/azusaEstimator.js";
import { runDanielEstimatorFromText } from "./counter/js/estimator/danielEstimator.js";

const here = path.dirname(fileURLToPath(import.meta.url));

const OPTIONS = {
    speedRate: 1.0,
    odFlag: null,
    cvtFlag: null,
    withGraph: false,
    extendedEstimationRange: false,
    enableAlwaysShowLNDifficulty: false,
    forceSunnyReferenceHo: true,
    forceSunnyWindow: true,
    enableAnalyzeLN: true,
    display6kLevel: true,
    classicMode: false,
    etternaVersion: "0.72.3",
    companellaEtternaVersion: "0.74.0",
};

const files = [];
for (const sub of ["charts", "real"]) {
    const dir = path.join(here, sub);
    if (!fs.existsSync(dir)) continue;
    for (const f of fs.readdirSync(dir).filter((x) => x.endsWith(".osu")).sort()) {
        files.push({ dir: sub, name: f, full: path.join(dir, f) });
    }
}

const pick = (d) => (d == null ? null : {
    primaryNumeric: d.primaryNumeric,
    blendNumeric: d.blendNumeric,
    danielNumeric: d.danielNumeric,
    danielNumericForBlend: d.danielNumericForBlend,
    danielHasNativeNumeric: d.danielHasNativeNumeric,
    sunnyNumeric: d.sunnyNumeric,
    notes: d.notes,
    calibratedNumeric: d.calibratedNumeric,
    curveStats: d.curveStats,
    curveGapResidual: d.curveGapResidual,
    outputNumeric: d.outputNumeric,
    postCurveGapResidual: d.postCurveGapResidual,
    finalNumeric: d.finalNumeric,
    blend: d.blend,
});

// Sunny 参考的 star：从 sunnyNumeric = toFixed(clamp(2.85 + 1.33*star, -2, 20), 2) 反推会掉精度，
// 所以直接用 sunnystar 跑一遍取精确值。
const { runSunnyEstimatorFromText } = await import("./counter/js/estimator/sunnyEstimator.js");
const sunnyStarOf = (text, ho) => {
    try {
        const opts = ho ? { ...OPTIONS, cvtFlag: "HO" } : OPTIONS;
        const r = runSunnyEstimatorFromText(text, opts);
        return r?.star ?? null;
    } catch {
        return null;
    }
};

const out = [];
for (const f of files) {
    const text = fs.readFileSync(f.full, "utf8");
    const entry = { dir: f.dir, file: f.name };

    const guard = (fn) => { try { return fn(); } catch (e) { return { error: String(e?.message || e) }; } };

    const noHo = guard(() => runAzusaEstimatorFromText(text, { ...OPTIONS, forceSunnyReferenceHo: false }));
    const ho = guard(() => runAzusaEstimatorFromText(text, { ...OPTIONS, forceSunnyReferenceHo: true }));
    const daniel = guard(() => runDanielEstimatorFromText(text, OPTIONS));

    entry.azusaNoHo = noHo.error ? noHo : {
        star: noHo.star, lnRatio: noHo.lnRatio, columnCount: noHo.columnCount,
        estDiff: noHo.estDiff, numericDifficulty: noHo.numericDifficulty,
        numericDifficultyHint: noHo.numericDifficultyHint,
        rawNumericDifficulty: noHo.rawNumericDifficulty,
        debug: pick(noHo.debug),
        sunnyStarExact: sunnyStarOf(text, false),
    };
    entry.azusaHo = ho.error ? ho : {
        star: ho.star, lnRatio: ho.lnRatio, columnCount: ho.columnCount,
        estDiff: ho.estDiff, numericDifficulty: ho.numericDifficulty,
        numericDifficultyHint: ho.numericDifficultyHint,
        rawNumericDifficulty: ho.rawNumericDifficulty,
        debug: pick(ho.debug),
        sunnyStarExact: sunnyStarOf(text, true),
    };
    entry.daniel = daniel.error ? daniel : {
        star: daniel.star, lnRatio: daniel.lnRatio, columnCount: daniel.columnCount,
        estDiff: daniel.estDiff, numericDifficulty: daniel.numericDifficulty,
        numericDifficultyHint: daniel.numericDifficultyHint,
    };

    out.push(entry);
}

const target = path.join(here, "_azusa_debug_ref.json");
fs.writeFileSync(target, JSON.stringify(out, null, 1), "utf8");
console.log(`wrote ${target} (${out.length} charts)`);

for (const e of out) {
    console.log(`${(e.dir + "/" + e.file).padEnd(34)} noHO primary=${e.azusaNoHo?.debug?.primaryNumeric} blend=${e.azusaNoHo?.debug?.blendNumeric} cal=${e.azusaNoHo?.debug?.calibratedNumeric} final=${e.azusaNoHo?.debug?.finalNumeric} | HO sunny=${e.azusaHo?.debug?.sunnyNumeric} final=${e.azusaHo?.debug?.finalNumeric} [${e.azusaHo?.estDiff}]`);
}
