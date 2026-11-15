// 把**原版计数器**在这批谱面上的全部输出 dump 成 JSON —— 这是 C# 移植的对照基准。
//
// 覆盖：
//   parsed      : OsuFileParser.getParsedData() + timingPoints（C# OsuTextParser 对着它验）
//   sunny       : Sunny 星数/lnRatio/区间表档位（C# SunnyDiff）
//   sunnyWindow : LN 窗口（calculateLN）的 star / lnPartsRatio / typePercentageData（C# SunnyLnDiff）
//   azusa       : Azusa 的档位 + 数值（C# AzusaDiff）
//   daniel      : Daniel 的档位 + 数值（C# AzusaDiff 里的 Daniel 分支）
//   mixed       : Mixed 路由结果（决定卡片上到底显示谁）
//
// 用法：node dump_ref.mjs   →  写 ref_dump.json
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { OsuFileParser } from "./counter/js/parser/osuFileParser.js";
import { calculate } from "./counter/js/rework/sunnyAlgorithm.js";
import { calculateLN } from "./counter/js/rework/sunnyWindowAlgorithm.js";
import { runSunnyEstimatorFromText } from "./counter/js/estimator/sunnyEstimator.js";
import { runSunnyWindowEstimatorFromText } from "./counter/js/estimator/sunnyWindowEstimator.js";
import { runAzusaEstimatorFromText } from "./counter/js/estimator/azusaEstimator.js";
import { runDanielEstimatorFromText } from "./counter/js/estimator/danielEstimator.js";
import { runMixedEstimatorFromText } from "./counter/js/estimator/mixedEstimator.js";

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

function clean(value) {
    if (typeof value === "number") {
        if (!Number.isFinite(value)) return null;
        return Number(value.toFixed(6));
    }
    if (Array.isArray(value)) return value.map(clean);
    if (value && typeof value === "object") {
        const out = {};
        for (const [k, v] of Object.entries(value)) out[k] = clean(v);
        return out;
    }
    return value;
}

const out = [];

for (const f of files) {
    const text = fs.readFileSync(f.full, "utf8");
    const entry = { dir: f.dir, file: f.name };

    try {
        const parser = new OsuFileParser(text);
        parser.process();
        const parsed = parser.getParsedData();
        entry.parsed = clean({
            columnCount: parsed.columnCount,
            columns: parsed.columns,
            noteStarts: parsed.noteStarts,
            noteEnds: parsed.noteEnds,
            noteTypes: parsed.noteTypes,
            od: parsed.od,
            gameMode: parsed.gameMode,
            status: parsed.status,
            lnRatio: parsed.lnRatio,
            metaData: parsed.metaData,
            breaks: parsed.breaks,
            objectIntervals: parsed.objectIntervals,
            timingPoints: parser.timingPoints,
        });
    } catch (e) {
        entry.parsed = { error: String(e?.message || e) };
    }

    const guard = (fn) => {
        try {
            return clean(fn());
        } catch (e) {
            return { error: String(e?.message || e) };
        }
    };

    entry.sunny = guard(() => runSunnyEstimatorFromText(text, OPTIONS));

    entry.sunnyWindow = guard(() => {
        const r = runSunnyWindowEstimatorFromText(text, OPTIONS);
        return { star: r.star, lnRatio: r.lnRatio, estDiff: r.estDiff, lnStar: r.lnStar, typePercentageData: r.typePercentageData };
    });

    // 原始 calculateLN（含 lnPartsRatio / NoLN）——C# 直接对着这个验
    entry.calculateLN = {};
    for (const analyze of [false, true]) {
        entry.calculateLN[analyze ? "withAnalyzeLN" : "plain"] = guard(() => {
            const r = calculateLN(text, 1.0, null, null, { withGraph: false, enableAnalyzeLN: analyze });
            return {
                star: r?.star,
                lnRatio: r?.lnRatio,
                columnCount: r?.columnCount,
                lnPartsRatio: r?.lnPartsRatio,
                NoLN: r?.NoLN === true,
                typePercentageData: r?.typePercentageData,
            };
        });
    }

    // 原始 Sunny（数组形式）——C# SunnyDiff 的老基准，顺带一起 dump
    entry.calculateRaw = guard(() => {
        const r = calculate(text, 1.0, null, null, {});
        return Array.isArray(r) ? { star: r[0], lnRatio: r[1], columnCount: r[2] } : { star: r?.star, lnRatio: r?.lnRatio, columnCount: r?.columnCount };
    });

    entry.azusa = guard(() => runAzusaEstimatorFromText(text, { ...OPTIONS, forceSunnyReferenceHo: false }));
    entry.daniel = guard(() => runDanielEstimatorFromText(text, OPTIONS));
    entry.mixed = guard(() => {
        const r = runMixedEstimatorFromText(text, OPTIONS);
        return {
            star: r.star,
            lnRatio: r.lnRatio,
            estDiff: r.estDiff,
            numericDifficulty: r.numericDifficulty,
            numericDifficultyHint: r.numericDifficultyHint,
            actualEstimatorAlgorithm: r.actualEstimatorAlgorithm,
            mixedCompanellaPlan: r.mixedCompanellaPlan,
        };
    });

    out.push(entry);
}

const target = path.join(here, "ref_dump.json");
fs.writeFileSync(target, JSON.stringify(out, null, 1), "utf8");
console.log(`wrote ${target} (${out.length} charts, ${(fs.statSync(target).size / 1024).toFixed(0)} KB)`);
for (const e of out) {
    console.log(
        `${(e.dir + "/" + e.file).padEnd(34)} sunny=${e.sunny?.star} [${e.sunny?.estDiff}]  LNsr=${e.calculateLN?.withAnalyzeLN?.star}  azusa=[${e.azusa?.estDiff}] num=${e.azusa?.numericDifficulty}  mixed=[${e.mixed?.estDiff}] via ${e.mixed?.actualEstimatorAlgorithm}`,
    );
}
