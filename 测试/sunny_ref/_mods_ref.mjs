// 用户 2026-10-03：「rework 也要算上 DT 或其他 mod 情况下 LN 的数据；如果有其他数据
// 没有按照加 mod 数据算，也要修理」。
//
// 这个脚本按**计数器原版**的写法，在几种 mod 口径下把三条路都跑一遍：
//   • LN 窗口  calculateLN(osuText, speedRate, odFlag, null, {enableAnalyzeLN:true})
//   • Azusa     runAzusaEstimatorFromText(osuText, {speedRate, odFlag, forceSunnyReferenceHo:false})
//   • Daniel    runDanielEstimatorFromText(osuText, {speedRate, odFlag})
// 结果原样 dump（不截断、不四舍五入）给 C# 侧逐位对照（测试\TestMain.cs 的 CompareModdedModels）。
//
// 用法：node _mods_ref.mjs   →  写 _mods_ref.json
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { calculateLN } from "./counter/js/rework/sunnyWindowAlgorithm.js";
import { runAzusaEstimatorFromText } from "./counter/js/estimator/azusaEstimator.js";
import { runDanielEstimatorFromText } from "./counter/js/estimator/danielEstimator.js";

const here = path.dirname(fileURLToPath(import.meta.url));

// 和 _sunny_rate.mjs 同一批 mod 口径（rate + OD 换算）
const cases = [
    { name: "nm", rate: 1.0, odFlag: null },
    { name: "dt", rate: 1.5, odFlag: null },
    { name: "ht", rate: 0.75, odFlag: null },
    { name: "hr", rate: 1.0, odFlag: "HR" },
    { name: "hrdt", rate: 1.5, odFlag: "HR" },
];

const files = [];

for (const sub of ["charts", "real"]) {
    const dir = path.join(here, sub);
    if (!fs.existsSync(dir)) continue;
    for (const f of fs.readdirSync(dir).filter((x) => x.endsWith(".osu")).sort())
        files.push({ dir: sub, name: f, full: path.join(dir, f) });
}

const BASE = {
    cvtFlag: null, withGraph: false, forceSunnyReferenceHo: false,
    enableAnalyzeLN: true, extendedEstimationRange: false,
    enableAlwaysShowLNDifficulty: false, display6kLevel: true, classicMode: false,
};

const guard = (fn) => { try { return fn(); } catch (e) { return { error: String(e?.message || e) }; } };

const out = [];

for (const f of files) {
    const text = fs.readFileSync(f.full, "utf8");
    const row = { dir: f.dir, name: f.name, cases: {} };

    for (const c of cases) {
        const ln = guard(() => calculateLN(text, c.rate, c.odFlag, null, { enableAnalyzeLN: true }));
        const az = guard(() => runAzusaEstimatorFromText(text, { ...BASE, speedRate: c.rate, odFlag: c.odFlag }));
        const dn = guard(() => runDanielEstimatorFromText(text, { ...BASE, speedRate: c.rate, odFlag: c.odFlag }));

        row.cases[c.name] = {
            ln: ln?.error
                ? ln
                : (ln && typeof ln === "object"
                    ? {
                        star: ln.star,
                        lnRatio: ln.lnRatio,
                        lnPartsRatio: ln.lnPartsRatio,
                        noLn: ln.NoLN === true,
                        types: ln.typePercentageData ?? null,
                    }
                    : { raw: ln }),
            azusa: az?.error
                ? az
                : {
                    star: az.star,
                    lnRatio: az.lnRatio,
                    columns: az.columnCount,
                    estDiff: az.estDiff,
                    numeric: az.numericDifficulty,
                },
            daniel: dn?.error
                ? dn
                : {
                    star: dn.star,
                    lnRatio: dn.lnRatio,
                    columns: dn.columnCount,
                    estDiff: dn.estDiff,
                    numeric: dn.numericDifficulty,
                },
        };
    }

    out.push(row);
}

const target = path.join(here, "_mods_ref.json");
fs.writeFileSync(target, JSON.stringify(out), "utf8");
console.log(`wrote ${target} (${out.length} charts x ${cases.length} mod cases)`);

for (const r of out) {
    const nm = r.cases.nm;
    const dt = r.cases.dt;
    console.log(
        `${(r.dir + "/" + r.name).padEnd(40)} LN ${nm.ln?.star} -> ${dt.ln?.star} | ` +
        `Azusa ${nm.azusa?.numeric} -> ${dt.azusa?.numeric} | Daniel ${nm.daniel?.numeric} -> ${dt.daniel?.numeric}`,
    );
}
