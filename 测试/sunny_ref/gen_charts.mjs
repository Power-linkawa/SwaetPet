// 生成一批**合成** mania 谱面（确定性），给两边的 Sunny 当共同输入：
//   • 原版 JS（本目录 sunnyAlgorithm.js）
//   • 我移植的 C#（SwaetPet/SunnyDiff.cs）
// 这样两边吃的是同一批音符，输出的 rework 难度必须一致。
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const outDir = path.join(here, "charts");
fs.mkdirSync(outDir, { recursive: true });
for (const f of fs.readdirSync(outDir)) fs.unlinkSync(path.join(outDir, f));

function mulberry32(seed) {
    let a = seed >>> 0;
    return () => {
        a |= 0;
        a = (a + 0x6d2b79f5) | 0;
        let t = Math.imul(a ^ (a >>> 15), 1 | a);
        t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
        return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
}

function writeChart(name, keys, od, notes, bpm = 180) {
    const lines = [
        "osu file format v14",
        "",
        "[General]",
        "Mode: 3",
        "",
        "[Difficulty]",
        `CircleSize:${keys}`,
        "HPDrainRate:7",
        `OverallDifficulty:${od}`,
        "ApproachRate:5",
        "",
        "[TimingPoints]",
        `0,${(60000 / bpm).toFixed(6)},4,2,1,60,1,0`,
        "",
        "[HitObjects]",
    ];

    for (const n of notes) {
        const x = Math.floor(((n.col + 0.5) * 512) / keys);
        const y = 192;
        if (n.end && n.end > n.time) {
            lines.push(`${x},${y},${Math.round(n.time)},128,0,${Math.round(n.end)}:0:0:0:0:`);
        } else {
            lines.push(`${x},${y},${Math.round(n.time)},1,0,0:0:0:0:`);
        }
    }

    fs.writeFileSync(path.join(outDir, name), lines.join("\n") + "\n", "utf8");
}

// 1) 纯 4K 散点流：16 分密度的单键流
{
    const notes = [];
    const step = 60000 / 180 / 4;
    let col = 0;

    for (let i = 0; i < 900; i++) {
        notes.push({ col: col % 4, time: 1000 + i * step });
        col += i % 7 === 3 ? 2 : 1;
    }

    writeChart("01_stream4k.osu", 4, 8, notes);
}

// 2) 纵连（jacks）：同一列连着点
{
    const notes = [];
    const step = 60000 / 200 / 4;
    let t = 1000;
    let col = 0;

    while (t < 60000) {
        const len = 3 + (col % 4);
        for (let i = 0; i < len; i++) notes.push({ col, time: t + i * step });
        t += len * step + step * 2;
        col = (col + 1) % 4;
    }

    writeChart("02_jacks4k.osu", 4, 8.5, notes, 200);
}

// 3) 多押（和弦）为主
{
    const notes = [];
    const step = 60000 / 170 / 2;
    let t = 1000;
    let k = 0;

    while (t < 70000) {
        const size = 2 + (k % 2);
        for (let i = 0; i < size; i++) notes.push({ col: (k + i * 2) % 4, time: t });
        t += step;
        k += 1;
    }

    writeChart("03_chords4k.osu", 4, 8, notes, 170);
}

// 4) 长条图（LN 很密）
{
    const notes = [];
    const step = 60000 / 160 / 2;
    let t = 1000;
    let k = 0;

    while (t < 80000) {
        const col = k % 4;
        const hold = k % 3 === 0 ? step * 3 : 0;
        notes.push({ col, time: t, end: hold > 0 ? t + hold : 0 });
        if (k % 2 === 1) notes.push({ col: (col + 2) % 4, time: t });
        t += step;
        k += 1;
    }

    writeChart("04_ln4k.osu", 4, 8, notes, 160);
}

// 5) 混合 + 变速段（时间不均匀）
{
    const rnd = mulberry32(20261002);
    const notes = [];
    let t = 1000;

    while (t < 90000) {
        const gap = 30 + rnd() * 120;
        notes.push({ col: Math.floor(rnd() * 4), time: t, end: rnd() < 0.25 ? t + gap * (1 + rnd() * 3) : 0 });
        if (rnd() < 0.3) notes.push({ col: Math.floor(rnd() * 4), time: t });
        t += gap;
    }

    writeChart("05_mixed4k.osu", 4, 8.3, notes);
}

// 6) 7K
{
    const notes = [];
    const step = 60000 / 175 / 4;
    let t = 1000;
    let k = 0;

    while (t < 70000) {
        notes.push({ col: k % 7, time: t });
        if (k % 5 === 0) notes.push({ col: (k + 3) % 7, time: t });
        t += step;
        k += 1;
    }

    writeChart("06_stream7k.osu", 7, 8, notes, 175);
}

// 7) 稀疏慢图（低难）
{
    const notes = [];
    let t = 1000;

    for (let i = 0; i < 200; i++) {
        notes.push({ col: i % 4, time: t });
        t += 250;
    }

    writeChart("07_sparse4k.osu", 4, 7, notes, 120);
}

// 8~12) 随机谱面（不同种子/键数/密度），专门用来覆盖边界
[4, 4, 5, 6, 10].forEach((keys, index) => {
    const rnd = mulberry32(1000 + index * 77);
    const notes = [];
    let t = 500 + rnd() * 500;

    while (t < 40000 + rnd() * 40000) {
        const col = Math.floor(rnd() * keys);
        const isLn = rnd() < 0.2;
        notes.push({ col, time: t, end: isLn ? t + 40 + rnd() * 400 : 0 });
        if (rnd() < 0.35) notes.push({ col: Math.floor(rnd() * keys), time: t });
        t += 25 + rnd() * 200;
    }

    writeChart(`08_random${index}_${keys}k.osu`, keys, 6 + rnd() * 4, notes, 140 + Math.floor(rnd() * 80));
});

const files = fs.readdirSync(outDir).sort();
console.log(`生成 ${files.length} 张：${files.join(", ")}`);
