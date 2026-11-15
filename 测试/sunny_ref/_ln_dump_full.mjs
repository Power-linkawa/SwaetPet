// 临时脚本（带 _ln_ 前缀）：给 LN 窗口算法（sunnyWindowAlgorithm.calculateLN）单独 dump 一份
// **全精度**基准。
//
// 为什么需要它：ref_dump.json 是 dump_ref.mjs 用 clean() 生成的，clean() 把所有数字
// Number(v.toFixed(6)) 截到 6 位小数 —— 拿它做 1e-9 判据在物理上不可能（参考值本身
// 就带 5e-7 的量化误差）。所以这里原样 dump 不截断的 parsed + calculateLN 结果，
// 供 C# 侧（测试\LnCheck.cs）做逐位对照。
//
// 用法：node _ln_dump_full.mjs   →  写 _ln_ref_full.json（不碰 ref_dump.json）
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { OsuFileParser } from "./counter/js/parser/osuFileParser.js";
import { calculateLN } from "./counter/js/rework/sunnyWindowAlgorithm.js";

const here = path.dirname(fileURLToPath(import.meta.url));

const files = [];
for (const sub of ["charts", "real"]) {
    const dir = path.join(here, sub);
    if (!fs.existsSync(dir)) continue;
    for (const f of fs.readdirSync(dir).filter((x) => x.endsWith(".osu")).sort()) {
        files.push({ dir: sub, name: f, full: path.join(dir, f) });
    }
}

// 不截断、不四舍五入：直接 JSON.stringify 的数字（17 位有效足够还原 double）
const out = [];

for (const f of files) {
    const text = fs.readFileSync(f.full, "utf8");
    const entry = { dir: f.dir, file: f.name };

    try {
        const parser = new OsuFileParser(text);
        parser.process();
        const parsed = parser.getParsedData();
        entry.parsed = {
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
        };
    } catch (e) {
        entry.parsed = { error: String(e?.message || e) };
    }

    const guard = (fn) => {
        try {
            const v = fn();
            return v;
        } catch (e) {
            return { error: String(e?.message || e) };
        }
    };

    entry.calculateLN = {};
    for (const analyze of [false, true]) {
        entry.calculateLN[analyze ? "withAnalyzeLN" : "plain"] = guard(() => {
            const r = calculateLN(text, 1.0, null, null, { withGraph: false, enableAnalyzeLN: analyze });
            if (r === -1 || r === -2) return { invalid: r };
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

    // 额外：几处中间量，C# 对不上时用来定位
    entry.debug = guard(() => {
        const LNPartsAll = calculateLN(text, 1.0, null, null, { withGraph: false, enableAnalyzeLN: true });
        return {
            star: LNPartsAll?.star,
            lnPartsRatio: LNPartsAll?.lnPartsRatio,
        };
    });

    out.push(entry);
}

const target = path.join(here, "_ln_ref_full.json");
fs.writeFileSync(target, JSON.stringify(out, null, 1), "utf8");
console.log(`wrote ${target} (${out.length} charts, ${(fs.statSync(target).size / 1024).toFixed(0)} KB)`);
for (const e of out) {
    const a = e.calculateLN.withAnalyzeLN;
    console.log(`${(e.dir + "/" + e.file).padEnd(46)} star=${a.star} lnParts=${a.lnPartsRatio} NoLN=${a.NoLN} tpd=${JSON.stringify(a.typePercentageData)}`);
}
