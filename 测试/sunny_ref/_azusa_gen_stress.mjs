// 临时脚本（_azusa_ 前缀）：生成一批**压力谱面**，用来把 C# 移植件和原版 JS 做更宽的交叉验证
// （现有 ref_dump.json 只有 13 张，pigeonhole 风险高）。
//
// 输出目录：_azusa_stress/（**不改 sunny_ref 下已有的任何东西**）
// 用法：node _azusa_gen_stress.mjs
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const dir = path.join(here, "_azusa_stress");
fs.mkdirSync(dir, { recursive: true });

// 确定性伪随机（xorshift32），保证每次生成同一批谱面
let seed = 0x1a2b3c4d;
function rnd() {
    seed ^= seed << 13; seed >>>= 0;
    seed ^= seed >>> 17;
    seed ^= seed << 5; seed >>>= 0;
    return seed / 0x100000000;
}
const pick = (arr) => arr[Math.floor(rnd() * arr.length)];
const between = (a, b) => a + rnd() * (b - a);

function buildChart(spec) {
    const lines = [];
    lines.push("osu file format v14", "");
    lines.push("[General]");
    lines.push("Mode: 3", "");
    lines.push("[Metadata]");
    lines.push(`Title:${spec.name}`);
    lines.push("Artist:stress");
    lines.push(`Version:${spec.name}`, "");
    lines.push("[Difficulty]");
    lines.push(`CircleSize:${spec.keys}`);
    lines.push(`OverallDifficulty:${spec.od}`);
    lines.push("ApproachRate:5");
    lines.push("HPDrainRate:5");
    lines.push("SliderMultiplier:1.4");
    lines.push("SliderTickRate:1", "");
    lines.push("[Events]");
    lines.push("//Background and Video events", "");
    lines.push("[TimingPoints]");
    lines.push("0,500,4,1,0,100,1,0");
    lines.push("", "[HitObjects]");

    const cols = spec.weights.map((w) => w).reduce((a, b) => a + b, 0);
    function chooseCol() {
        let r = rnd() * cols;
        for (let k = 0; k < spec.keys; k += 1) {
            r -= spec.weights[k];
            if (r <= 0) return k;
        }
        return spec.keys - 1;
    }

    let t = 500;
    let written = 0;
    while (written < spec.notes) {
        // 一拍里塞 notesPerBeat 个（和弦）
        const chordSize = Math.min(
            spec.maxChord,
            Math.max(1, Math.round(between(1, spec.maxChord + 0.499))),
        );
        const used = new Set();
        const times = [];
        const step = spec.beatMs / spec.perBeat;

        for (let c = 0; c < chordSize && written < spec.notes; c += 1) {
            let col = chooseCol();
            let guard = 0;
            while (used.has(col) && guard < 50) { col = chooseCol(); guard += 1; }
            if (used.has(col)) { used.clear(); }
            used.add(col);
            times.push([col, t]);
            written++;
        }

        for (const [col, time] of times) {
            const x = Math.floor((col + 0.5) * 512 / spec.keys);
            const isLn = rnd() < spec.lnRatio;
            if (isLn) {
                const len = Math.max(1, Math.round(spec.beatMs * between(0.5, 3)));
                lines.push(`${x},192,${Math.round(time)},128,0,${Math.round(time + len)}:0:0:0:0:`);
            } else {
                lines.push(`${x},192,${Math.round(time)},1,0,0:0:0:0:`);
            }
        }

        t += step;
        if (rnd() < spec.gapChance) t += spec.beatMs * between(1, 6); // 制造段落空隙
    }

    return lines.join("\n") + "\n";
}

const KEYS4 = ["a", "b", "c", "d"];
const specs = [];

// ① 常规密度、不同音符数（含 minNotes=80 的边界 |
specs.push({ name: "st_080_taps", keys: 4, notes: 80, od: 8, beatMs: 139, perBeat: 1, maxChord: 1, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });
specs.push({ name: "st_100_taps", keys: 4, notes: 100, od: 8, beatMs: 139, perBeat: 1, maxChord: 1, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });
specs.push({ name: "st_300_taps", keys: 4, notes: 300, od: 8, beatMs: 150, perBeat: 2, maxChord: 1, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });
specs.push({ name: "st_1200_taps", keys: 4, notes: 1200, od: 8, beatMs: 160, perBeat: 2, maxChord: 1, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });

// ② 和弦密集（4 键全按），触发 chordjackBoost 那一段
specs.push({ name: "st_chord_hard", keys: 4, notes: 800, od: 8, beatMs: 200, perBeat: 1, maxChord: 4, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });
specs.push({ name: "st_chord_full", keys: 4, notes: 600, od: 8, beatMs: 100, perBeat: 1, maxChord: 4, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });

// ③ 列不平衡（anchorImbalance 拉满）
specs.push({ name: "st_imbalance", keys: 4, notes: 700, od: 8, beatMs: 120, perBeat: 2, maxChord: 2, lnRatio: 0, gapChance: 0, weights: [8, 1, 1, 1] });
specs.push({ name: "st_imbalance2", keys: 4, notes: 700, od: 8, beatMs: 120, perBeat: 2, maxChord: 2, lnRatio: 0, gapChance: 0, weights: [6, 3, 1, 1] });

// ④ 长条占比扫一遍（0.18 那条 rcLnRatioLimit 附近）
for (const ln of [0.05, 0.12, 0.18, 0.35, 0.6, 0.9]) {
    specs.push({ name: `st_ln_${String(ln).replace(".", "")}`, keys: 4, notes: 900, od: 8, beatMs: 150, perBeat: 2, maxChord: 2, lnRatio: ln, gapChance: 0, weights: [1, 1, 1, 1] });
}

// ⑤ jack 密集（同列连点）
specs.push({ name: "st_jack", keys: 4, notes: 900, od: 8, beatMs: 90, perBeat: 1, maxChord: 1, lnRatio: 0, gapChance: 0, weights: [3, 3, 1, 1] });

// ⑥ 段落空隙（times[0] / 尾均值 / 密度那几段）
specs.push({ name: "st_gaps", keys: 4, notes: 1000, od: 8, beatMs: 140, perBeat: 2, maxChord: 2, lnRatio: 0.1, gapChance: 0.12, weights: [1, 1, 1, 1] });

// ⑦ 极快 / 极慢（avgNPS 进出 midSpeedBonus 的两个 clamp）
specs.push({ name: "st_fast", keys: 4, notes: 1400, od: 8, beatMs: 60, perBeat: 4, maxChord: 2, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });
specs.push({ name: "st_slow", keys: 4, notes: 600, od: 8, beatMs: 400, perBeat: 1, maxChord: 2, lnRatio: 0.2, gapChance: 0.05, weights: [1, 1, 1, 1] });

// ⑧ 各种 OD（影响 Sunny 的 x，以及 Daniel 固定 od=9 那条）
for (const od of [0, 5, 9, 10, 10.9]) {
    specs.push({ name: `st_od_${String(od).replace(".", "")}`, keys: 4, notes: 700, od, beatMs: 150, perBeat: 2, maxChord: 2, lnRatio: 0.1, gapChance: 0, weights: [1, 1, 1, 1] });
}

// ⑨ 长图（lengthBoost 打到 cap=3.5）
specs.push({ name: "st_long", keys: 4, notes: 3000, od: 8, beatMs: 150, perBeat: 2, maxChord: 2, lnRatio: 0.05, gapChance: 0.02, weights: [1, 1, 1, 1] });

// ⑩ 其它键数（Invalid / Daniel 回退 / 区间表那几条）
for (const keys of [5, 6, 7, 8, 9, 10]) {
    specs.push({
        name: `st_${keys}k`, keys, notes: 700, od: 8, beatMs: 150, perBeat: 2, maxChord: 2,
        lnRatio: 0.12, gapChance: 0, weights: new Array(keys).fill(1),
    });
}

// ⑪ 6K / 7K / 10K 高难（让 Daniel 的区间表真的查到档位，而不是 "< xxx low"）
specs.push({ name: "st_6k_dense", keys: 6, notes: 1600, od: 9, beatMs: 70, perBeat: 3, maxChord: 3, lnRatio: 0, gapChance: 0, weights: new Array(6).fill(1) });
specs.push({ name: "st_7k_dense", keys: 7, notes: 1800, od: 9, beatMs: 65, perBeat: 3, maxChord: 3, lnRatio: 0.08, gapChance: 0, weights: new Array(7).fill(1) });
specs.push({ name: "st_10k_dense", keys: 10, notes: 2000, od: 9, beatMs: 60, perBeat: 4, maxChord: 4, lnRatio: 0, gapChance: 0, weights: new Array(10).fill(1) });

// ⑫ 没音符 / 极短（TooShort 分支）
specs.push({ name: "st_079_taps", keys: 4, notes: 79, od: 8, beatMs: 150, perBeat: 1, maxChord: 1, lnRatio: 0, gapChance: 0, weights: [1, 1, 1, 1] });

for (const spec of specs) {
    const text = buildChart(spec);
    fs.writeFileSync(path.join(dir, `${spec.name}.osu`), text, "utf8");
}

console.log(`wrote ${specs.length} charts to ${dir}`);
