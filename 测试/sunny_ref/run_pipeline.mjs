// 用**原版计数器**的整条分析管线跑一张真谱面，把卡片上每个数字的来源打出来。
//
// 为什么要有这个：真机上"rework 难度 / 米档位 / 面档位 / LN% / 键型"来自
// ManiaMapAnalyser 的 Mixed 估算链（Sunny 打底 → 按 lnRatio 分流 Roxy/Azusa/Daniel）+
// SunnyWindow 的 LN 部分。光看代码容易猜错口径，这里直接复现卡片。
//
// 用法：node run_pipeline.mjs [谱面路径...]   不给路径就跑 real/ 里所有 .osu
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { runAnalysisPipeline } from "./counter/js/pipeline/runAnalysisPipeline.js";
import { runSunnyEstimatorFromText } from "./counter/js/estimator/sunnyEstimator.js";
import { runSunnyWindowEstimatorFromText } from "./counter/js/estimator/sunnyWindowEstimator.js";
import { runRoxyEstimatorFromText } from "./counter/js/estimator/roxyEstimator.js";
import { runAzusaEstimatorFromText } from "./counter/js/estimator/azusaEstimator.js";
import { runMixedEstimatorFromText } from "./counter/js/estimator/mixedEstimator.js";
import { runDanielEstimatorFromText } from "./counter/js/estimator/danielEstimator.js";
import { PATTERNS_CONFIG } from "./counter/js/patterns/config.js";

const here = path.dirname(fileURLToPath(import.meta.url));

// 用户的设置（settings.json 里的值）——要和真机一致，否则口径不对
const OPTIONS = {
    speedRate: 1.0,
    odFlag: null,
    cvtFlag: null,
    withGraph: false,
    extendedEstimationRange: false,
    enableAlwaysShowLNDifficulty: false,
    forceSunnyReferenceHo: true,
    forceSunnyWindow: true,
    enableAnalyzeLN: false,
    display6kLevel: true,
    withPattern: true,
    withEtterna: true,
    withInterlude: true,
    withPpMetrics: false,
    classicMod: false,
    etternaVersion: "0.72.3",
    companellaEtternaVersion: "0.74.0",
};

const ALGORITHM = "Mixed";

function num(x) {
    return typeof x === "number" && Number.isFinite(x) ? Number(x.toFixed(6)) : x;
}

function shrink(obj) {
    // 只保留标量 + 小对象，避免把 graph/report 全打出来
    const out = {};
    for (const [k, v] of Object.entries(obj ?? {})) {
        if (v === null || v === undefined) out[k] = v;
        else if (typeof v === "number") out[k] = num(v);
        else if (typeof v === "string" || typeof v === "boolean") out[k] = v;
        else if (Array.isArray(v)) out[k] = `[${v.length}]`;
        else out[k] = "<object>";
    }
    return out;
}

async function probeOne(file) {
    const rawText = fs.readFileSync(file, "utf8");
    const report = { file: path.basename(file) };

    report.thresholds = {
        LN_MODE_LOW: PATTERNS_CONFIG.LN_MODE_LOW_THRESHOLD,
        LN_MODE_HIGH: PATTERNS_CONFIG.LN_MODE_HIGH_THRESHOLD,
    };

    // 各估算器单独跑一遍，看清楚是哪一个赢的
    const sunny = runSunnyEstimatorFromText(rawText, OPTIONS);
    report.sunny = shrink(sunny);

    const win = runSunnyWindowEstimatorFromText(rawText, OPTIONS);
    report.sunnyWindow = shrink(win);

    const mixed = runMixedEstimatorFromText(rawText, OPTIONS);
    report.mixed = shrink(mixed);
    report.mixed.mixedCompanellaPlan = mixed.mixedCompanellaPlan;

    try {
        report.roxy = shrink(runRoxyEstimatorFromText(rawText, OPTIONS));
        report.roxy.debug = mixed?.debug === undefined ? undefined : undefined;
    } catch (e) {
        report.roxy = { error: String(e?.message || e) };
    }

    try {
        report.azusa = shrink(runAzusaEstimatorFromText(rawText, { ...OPTIONS, forceSunnyReferenceHo: false }));
    } catch (e) {
        report.azusa = { error: String(e?.message || e) };
    }

    try {
        report.daniel = shrink(runDanielEstimatorFromText(rawText, OPTIONS));
    } catch (e) {
        report.daniel = { error: String(e?.message || e) };
    }

    // 整条管线（含 ett MSD / interlude / pattern）
    try {
        const p = await runAnalysisPipeline({ rawText, estimatorAlgorithm: ALGORITHM, options: OPTIONS });
        report.pipeline = {
            actualEstimatorAlgorithm: p.actualEstimatorAlgorithm,
            rework: shrink(p.rework),
            sunnyStar: num(p.sunnyStar),
            sunnyWindow: shrink(p.sunnyWindow ?? {}),
            sixKConst: p.sixKConst,
            interludeStar: num(p.interludeStar),
            interludeError: p.interludeError,
            ettError: p.ettError,
            patternError: p.patternError,
            msd: p.ettResult ? shrink(p.ettResult) : null,
            companellaEttError: p.companellaEttError,
            companellaMsd: p.companellaEttResult ? shrink(p.companellaEttResult) : null,
            pattern: p.patternReport
                ? {
                    Category: p.patternReport.Category,
                    ModeTag: p.patternReport.ModeTag,
                    LNPercent: num(p.patternReport.LNPercent),
                    HBRowRatio: num(p.patternReport.HBRowRatio),
                    SVAmount: p.patternReport.SVAmount,
                    clusters: (p.patternReport.Clusters ?? []).slice(0, 6).map((c) => ({
                        Pattern: c.Pattern,
                        Amount: num(c.Amount),
                        BPM: num(c.BPM),
                        SpecificTypes: (c.SpecificTypes ?? []).slice(0, 4),
                    })),
                }
                : null,
        };
    } catch (e) {
        report.pipeline = { error: String(e?.stack || e) };
    }

    return report;
}

const args = process.argv.slice(2);
let files = args;

if (files.length === 0) {
    const dir = path.join(here, "real");
    files = fs.existsSync(dir)
        ? fs.readdirSync(dir).filter((x) => x.endsWith(".osu")).map((x) => path.join(dir, x))
        : [];
}

const out = [];
for (const f of files) {
    try {
        out.push(await probeOne(f));
    } catch (e) {
        out.push({ file: path.basename(f), error: String(e?.stack || e) });
    }
}

console.log(JSON.stringify(out, null, 1));
