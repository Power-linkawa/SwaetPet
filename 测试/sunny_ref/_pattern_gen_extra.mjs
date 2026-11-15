// 额外合成谱面的生成器 —— 补 `charts/` 那批的覆盖率缺口（Wildcard / Coordination / Density / SV / 各种具体类型）。
//
// ⚠️ 硬约束：**同一列同一时刻不许有重叠音符**，否则 patternOsuParser 会抛
//    `Stacked note at …, column …, coincides with 3/4`（合成器里用 lastEnd[] 直接防住；
//    另外 LN 尾时间点之后**严格**才能在同一列放下一个音符 —— 尾时间点本身也会抛，见下方注释）。
//
// 用法：node _pattern_gen_extra.mjs   →  写 _pattern_extra/*.osu
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const here = path.dirname(fileURLToPath(import.meta.url));
const outDir = path.join(here, "_pattern_extra");

const STEP = 125;          // 120BPM 的 16 分音符间隔（MsPerBeat = STEP * 4 = 500）
const MSPB = 500;

// ── 谱面构造小工具 ────────────────────────────────────────────────────────────────

function mk(keys, opts = {}) {
    return {
        keys,
        timing: opts.timing ?? null,
        events: [],
        cursor: 0,
        lastEnd: new Array(keys).fill(-1e15),
    };
}

/** 在当前时间点放一组普通键（和弦），然后把时间轴推进 step。 */
function tap(ch, cols, step = STEP) {
    const t = ch.cursor;

    for (const c of cols) {
        if (t <= ch.lastEnd[c])
            throw new Error(`tap overlap col ${c} at ${t} (lastEnd=${ch.lastEnd[c]})`);

        ch.events.push({ col: c, time: t, end: null });
        ch.lastEnd[c] = t;
    }

    ch.cursor += step;
}

/** 在当前时间点起一个长条（占 rows 个 STEP），**不**推进时间轴。 */
function hold(ch, col, rows, at = null) {
    const t = at ?? ch.cursor;

    if (t <= ch.lastEnd[col])
        throw new Error(`hold overlap col ${col} at ${t} (lastEnd=${ch.lastEnd[col]})`);

    ch.events.push({ col, time: t, end: t + STEP * rows });
    ch.lastEnd[col] = t + STEP * rows;
}

/** 递推一串和弦（每个和弦一行）。 */
function seq(ch, chords, step = STEP) {
    for (const c of chords)
        tap(ch, c, step);
}

/** 把光标挪到某个绝对时间（下一个事件就从那儿开始）。 */
function at(ch, t) {
    ch.cursor = t;
}

/** 显式指定头/尾时刻的长条。 */
function holdMs(ch, col, start, end) {
    if (start <= ch.lastEnd[col])
        throw new Error(`holdMs overlap col ${col} at ${start} (lastEnd=${ch.lastEnd[col]})`);

    ch.events.push({ col, time: start, end });
    ch.lastEnd[col] = end;
}

/** 在绝对时刻 t 放一组普通键。 */
function tapAt(ch, cols, t) {
    for (const c of cols) {
        if (t <= ch.lastEnd[c])
            throw new Error(`tapAt overlap col ${c} at ${t} (lastEnd=${ch.lastEnd[c]})`);

        ch.events.push({ col: c, time: t, end: null });
        ch.lastEnd[c] = t;
    }

    ch.cursor = Math.max(ch.cursor, t);
}

/**
 * 一串「LN 头列集合」：每组持续一步，下一组开始的那一行正好是上一组的释放行 ——
 * 这样每一行都是「头行」，正好喂给 headRows()（Density / Wildcard 那些匹配器要的形态）。
 * ⚠️ 相邻两组的列不能相交（那样同一列就重叠了，parser 会抛 Stacked LN）。
 */
function lnHeads(ch, sets, step = STEP) {
    for (const set of sets) {
        const t = ch.cursor;

        for (const c of set) {
            if (t <= ch.lastEnd[c])
                throw new Error(`lnHeads overlap col ${c} at ${t} (lastEnd=${ch.lastEnd[c]})`);

            ch.events.push({ col: c, time: t, end: t + step });
            ch.lastEnd[c] = t + step;
        }

        ch.cursor += step;
    }
}

function render(ch) {
    const lines = [];

    lines.push("osu file format v14", "");
    lines.push("[General]");
    lines.push("AudioFilename: audio.mp3");
    lines.push("Mode: 3", "");
    lines.push("[Metadata]");
    lines.push("Title:pattern_extra");
    lines.push("Artist:swaet");
    lines.push("Creator:swaet");
    lines.push("Version:test", "");
    lines.push("[Difficulty]");
    lines.push(`CircleSize:${ch.keys}`);
    lines.push("OverallDifficulty:8", "");
    lines.push("[TimingPoints]");

    if (ch.timing)
        for (const t of ch.timing) lines.push(t);
    else
        lines.push("0,500,4,2,1,100,1,0");

    lines.push("", "[HitObjects]");

    const events = [...ch.events].sort((a, b) => a.time - b.time || a.col - b.col);

    for (const e of events) {
        // x 落在列中心：col = trunc(x / 512 * keys)
        const x = Math.floor((e.col + 0.5) * 512 / ch.keys);

        if (e.end == null)
            lines.push(`${x},192,${e.time},1,0,0:0:0:0:`);
        else
            lines.push(`${x},192,${e.time},128,0,${e.end}:0:0:0:0:`);
    }

    return lines.join("\n") + "\n";
}

// ── 4K ───────────────────────────────────────────────────────────────────────────

/** 纯 stream：全部单键、无连点、方向来回 → Stream（Rolls / Trills / Minitrills）。 */
function c01_stream4k() {
    const ch = mk(4);
    const pat = [[0], [1], [2], [3], [2], [1], [0], [1], [2], [3], [1], [2], [3], [2], [1], [0],
        [3], [2], [1], [0], [2], [1], [0], [1]];
    for (let r = 0; r < 6; r += 1) seq(ch, pat);
    return ch;
}

/** trill / minitrill：0-1 交替（Trills），0-1-0-2 交替（Minitrills）。 */
function c02_trill4k() {
    const ch = mk(4);
    for (let i = 0; i < 20; i += 1) seq(ch, [[0], [1]]);
    seq(ch, [[0], [1], [0], [2], [0], [1], [0], [2], [0], [3], [0], [2], [0], [1], [0], [3]]);
    for (let i = 0; i < 16; i += 1) seq(ch, [[2], [3]]);
    seq(ch, [[2], [3], [2], [1], [2], [3], [2], [0], [2], [1], [2], [3], [2], [0], [2], [1]]);
    for (let i = 0; i < 12; i += 1) seq(ch, [[0], [1]]);
    return ch;
}

/** roll：0→1→2→3 单向跑动（三个同方向 = Rolls）。 */
function c03_roll4k() {
    const ch = mk(4);
    seq(ch, [[0], [1], [2], [3], [2], [3], [1], [2], [3], [2], [3], [1]]);
    seq(ch, [[3], [2], [1], [0], [1], [0], [2], [1], [0], [1], [0], [2]]);
    seq(ch, [[0], [1], [2], [3], [1], [2], [3], [2], [1], [0], [2], [3]]);
    return ch;
}

/** minijack / longjack / glut / chordjack 混在一起（Jacks 核心要有 Jacks &gt; 1 的行）。 */
function c04_jacks4k() {
    const ch = mk(4);

    // minijack：单列连点（核心那行 Jacks=2 → CORE_JACKS）
    seq(ch, [[2, 3], [0, 1], [0, 1], [0, 2], [0, 3], [0, 1], [0, 2], [3, 1]]);

    // glut：[1,2] → [0,2] → [0,3]（a 里没有 b∩c 的列）
    seq(ch, [[1, 2], [1, 2], [1, 2], [0, 2], [0, 3], [1, 3], [2, 3]]);

    // chordjack：3 押 → 2 押
    seq(ch, [[0, 1, 2], [0, 1, 2], [0, 1], [2, 3], [1, 2, 3], [1, 2, 3], [1, 3], [0, 2]]);

    // 长连点（同一列连续 5 行）
    seq(ch, [[0, 1], [0, 2], [0, 3], [0, 1], [0, 2], [0, 3], [0, 1]]);

    // minijack 单键
    seq(ch, [[3], [3], [1], [2], [2], [0], [3], [3], [2], [1]]);
    return ch;
}

/** jumpstream：2 押 + 单键交替（[2,1,1~2,1~2]，且后两行无连点）。 */
function c05_jumpstream4k() {
    const ch = mk(4);
    seq(ch, [[2, 3], [0], [1, 3], [2], [0, 1], [3], [0, 2], [1]]);
    seq(ch, [[1, 2], [3], [0, 2], [1], [2, 3], [0], [1, 3], [2]]);
    seq(ch, [[0, 3], [1], [0, 2], [3], [1, 2], [0], [1, 3], [2]]);
    return ch;
}

/** handstream：3 押 + 单键/双键（后三行无连点）。 */
function c06_handstream4k() {
    const ch = mk(4);
    seq(ch, [[0, 1, 2], [3], [1, 2], [0, 3], [0, 1, 3], [2], [0, 3], [1, 2]]);
    seq(ch, [[1, 2, 3], [0], [1, 3], [0, 2], [0, 2, 3], [1], [0, 2], [1, 3]]);
    return ch;
}

/** jumptrill：双押整体左右跳（[0,1] ↔ [2,3]）。 */
function c07_jumptrill4k() {
    const ch = mk(4);
    for (let i = 0; i < 12; i += 1) seq(ch, [[0, 1], [2, 3]]);
    for (let i = 0; i < 12; i += 1) seq(ch, [[1, 2], [3, 0]]);
    return ch;
}

/** split trill：[0,2] ↔ [1,3]（不是 roll）。 */
function c08_splittrill4k() {
    const ch = mk(4);
    for (let i = 0; i < 16; i += 1) seq(ch, [[0, 2], [1, 3]]);
    for (let i = 0; i < 12; i += 1) seq(ch, [[0, 3], [1, 2]]);
    return ch;
}

/** quadstream：4 押 + 后续行不连点。 */
function c09_quadstream4k() {
    const ch = mk(4);
    seq(ch, [[0, 1, 2, 3], [0], [1, 2], [3, 0], [1, 2, 3, 0], [1], [2, 3], [0, 1]]);
    seq(ch, [[2, 3, 0, 1], [2], [3, 0], [1, 2], [3, 0, 1, 2], [3], [0, 1], [2, 3]]);
    return ch;
}

/** 稀疏图 → Uncategorised。 */
function c10_sparse4k() {
    const ch = mk(4);
    seq(ch, [[0], [3], [1], [2], [0], [1], [3], [2]], 700);
    return ch;
}

/** 长条 + 普通键（HB 行）：Coordination / Density / Wildcard + Column Lock。 */
function c11_ln4k() {
    const ch = mk(4);

    // 每段：0 列长条 8 行，期间在 1/2/3 列补普通键（1 列有 3 个 125ms 间隔的命中 → Column Lock）
    for (let seg = 0; seg < 4; seg += 1) {
        const base = seg * 1200;
        at(ch, base);
        hold(ch, 0, 8, base);
        tap(ch, [1], STEP);                                   // HB 行（HEAD + NORMAL）
        at(ch, base + STEP);
        tap(ch, [1], STEP);
        at(ch, base + STEP * 2);
        tap(ch, [1], STEP);
        at(ch, base + STEP * 3);
        tap(ch, [2], STEP);
        at(ch, base + STEP * 4);
        tap(ch, [3], STEP);
        at(ch, base + STEP * 5);
        tap(ch, [2, 3], STEP);
        at(ch, base + STEP * 6);
        tap(ch, [1], STEP);
        at(ch, base + 1000);
        tap(ch, [2, 3], STEP);
    }

    return ch;
}

/** LN 反向填充（Inverse）：3 列长持 + 第 4 列反复 尾→头，间隔相等。 */
function c12_ln_inverse4k() {
    const ch = mk(4);

    for (let rep = 0; rep < 3; rep += 1) {
        const base = rep * 4000;
        at(ch, base);

        // 0/1/2 列从 base 一直持到 base+2000
        hold(ch, 0, 16, base);
        hold(ch, 1, 16, base);
        hold(ch, 2, 16, base);

        // 3 列：4 个短长条，头/尾交错 → 每个 body 行都有 3 条 BODY
        // ⚠️ 下一个头必须**严格**大于上一个尾：等于尾时间点时 parser 会抛
        //    `Stacked LN at …, head coincides with 3`（尾行已经是 HOLDBODY）。
        for (let i = 0; i < 4; i += 1) {
            at(ch, base + 500 * i);
            hold(ch, 3, 3, base + 500 * i);
        }

        at(ch, base + 2000);
        tap(ch, [3], STEP);
    }

    return ch;
}

/** SV（绿线）+ 正常键型：SVAmount 非 0 但远低于阈值。 */
function c13_sv4k() {
    const ch = mk(4, {
        timing: [
            "0,500,4,2,1,100,1,0",
            "1000,-50,4,2,1,100,0,0",     // ×2
            "1500,-100,4,2,1,100,0,0",    // ×1
            "2000,-200,4,2,1,100,0,0",    // ×0.5
            "2500,-100,4,2,1,100,0,0",    // ×1
            "3000,-50,4,2,1,100,0,0",     // ×2
        ],
    });

    const pat = [[0], [1], [2], [3], [2], [1], [0], [1]];
    for (let r = 0; r < 12; r += 1) seq(ch, pat);

    return ch;
}

/**
 * SV 极端 → `Math.max(total, SV_AMOUNT_THRESHOLD + 1)` 那一支：
 * BPM 12（&lt;= SV_EXTREME_BPM_MIN=20）→ extreme，且 total 很小 → 结果正好 2001。
 */
function c14_sv_extreme4k() {
    const ch = mk(4, {
        timing: [
            "0,500,4,2,1,100,1,0",
            "100,-50,4,2,1,100,0,0",      // ×2
            "200,-100,4,2,1,100,0,0",     // ×1
            "300,5000,4,2,1,100,1,0",     // 12 BPM → extreme
        ],
    });

    // 谱面只到 300ms（total = 100 < 2001 → 取 2001）
    at(ch, 0);
    tap(ch, [0], 100);
    tap(ch, [1], 100);
    tap(ch, [2], 100);

    return ch;
}

/** 复速（两条红线，比值 4）→ extreme 那一支的另一条路径。 */
function c15_sv_bpm_ratio4k() {
    const ch = mk(4, {
        timing: [
            "0,500,4,2,1,100,1,0",
            "1000,-50,4,2,1,100,0,0",
            "2000,-100,4,2,1,100,0,0",
            "3000,-200,4,2,1,100,0,0",
            "4000,2000,4,2,1,100,1,0",    // 30 BPM，和 120BPM 比值 4
        ],
    });

    const pat = [[0], [1], [2], [3], [1], [2], [0], [3]];
    for (let r = 0; r < 4; r += 1) seq(ch, pat);
    at(ch, 4000);
    tap(ch, [0], STEP);
    at(ch, 5000);
    tap(ch, [1, 2], STEP);

    return ch;
}

/** 故意制造 `Stacked note`（普通键压在长条身上）→ 两边都必须抛/返回 null。 */
function c16_stacked4k() {
    const ch = mk(4);
    hold(ch, 0, 8, 0);            // 0 列长条 0 → 1000
    at(ch, 0);
    tap(ch, [1], STEP);
    at(ch, 250);
    ch.events.push({ col: 0, time: 250, end: null });   // 硬塞：落在长条体内
    tap(ch, [2], STEP);
    return ch;
}

// ── 5K / 6K / 7K ─────────────────────────────────────────────────────────────────

function c17_stream5k() {
    const ch = mk(5);
    const pat = [[0], [1], [2], [3], [4], [3], [2], [1], [0], [2], [4], [1], [3], [0], [2], [4], [3], [1]];
    for (let r = 0; r < 8; r += 1) seq(ch, pat);
    return ch;
}

function c18_chords6k() {
    const ch = mk(6);

    // Double Stream / Dense Chordstream / Light Chordstream / Chord Rolls
    seq(ch, [[0, 1], [2, 3], [4, 5], [1, 2], [3, 4], [0, 5], [2, 4], [1, 3]]);
    seq(ch, [[0, 1, 2], [3, 4, 5], [1, 2, 3], [4, 5, 0], [2, 3, 4], [5, 0, 1]]);
    seq(ch, [[0, 1], [2], [3, 4], [5], [1, 2], [3], [4, 5], [0]]);
    seq(ch, [[0, 2], [1, 3], [4, 2], [5, 3], [0, 3], [1, 4], [2, 5], [3, 0]]);
    return ch;
}

function c19_stream7k() {
    const ch = mk(7);
    const pat = [[0], [1], [2], [3], [4], [5], [6], [5], [4], [3], [2], [1], [0],
        [2], [4], [6], [1], [3], [5], [0], [3], [6], [2], [5], [1], [4]];
    for (let r = 0; r < 6; r += 1) seq(ch, pat);
    return ch;
}

/** Brackets：三行 3+ 押、互不连点、和 &gt; 9。 */
function c20_brackets7k() {
    const ch = mk(7);
    seq(ch, [[1, 2, 3, 4], [0, 5, 6], [1, 2, 3, 4], [0, 5, 6], [2, 3, 4, 5], [0, 1, 6], [2, 3, 4, 5]]);
    seq(ch, [[0, 2, 4, 6], [1, 3, 5], [0, 2, 4, 6], [1, 3, 5], [0, 1, 5, 6], [2, 3, 4], [0, 1, 5, 6]]);
    return ch;
}

/** Chord Rolls：双押整体单向跑（[0,1] → [2,3] → [4,5]）。 */
function c21_chordroll7k() {
    const ch = mk(7);
    for (let i = 0; i < 8; i += 1) seq(ch, [[0, 1], [2, 3], [4, 5]]);
    for (let i = 0; i < 8; i += 1) seq(ch, [[6, 5], [3, 4], [1, 2]]);
    return ch;
}

/** 7K 长条图：DS / DCS / LCS Density + Inverse + Wildcard + Coordination。 */
function c22_ln7k() {
    const ch = mk(7);

    for (let seg = 0; seg < 3; seg += 1) {
        const base = seg * 1600;
        at(ch, base);
        hold(ch, 0, 10, base);
        hold(ch, 6, 10, base);
        tap(ch, [1], STEP);                       // HB 行

        at(ch, base + STEP);
        tap(ch, [2], STEP);
        at(ch, base + STEP * 2);
        tap(ch, [3], STEP);
        at(ch, base + STEP * 3);
        tap(ch, [4], STEP);
        at(ch, base + STEP * 4);
        tap(ch, [1, 5], STEP);
        at(ch, base + STEP * 5);
        tap(ch, [2, 3], STEP);
        at(ch, base + STEP * 6);
        tap(ch, [5], STEP);
        at(ch, base + 1000);
        tap(ch, [1, 2], STEP);
    }

    return ch;
}

/** 5K / 6K 的 "OTHER" 长条图（键数既不是 4 也不是 7 → SPECIFIC_OTHER）。 */
function c23_ln5k() {
    const ch = mk(5);

    for (let seg = 0; seg < 3; seg += 1) {
        const base = seg * 1600;
        at(ch, base);
        hold(ch, 4, 10, base);
        tap(ch, [3], STEP);                       // HB 行

        at(ch, base + STEP);
        tap(ch, [2], STEP);
        at(ch, base + STEP * 2);
        tap(ch, [1], STEP);
        at(ch, base + STEP * 3);
        tap(ch, [0], STEP);
        at(ch, base + STEP * 4);
        tap(ch, [1, 2], STEP);
        at(ch, base + STEP * 5);
        tap(ch, [0, 3], STEP);
        at(ch, base + 800);
        tap(ch, [1], STEP);
    }

    return ch;
}

function c24_ln6k() {
    const ch = mk(6);

    for (let seg = 0; seg < 3; seg += 1) {
        const base = seg * 1600;
        at(ch, base);
        hold(ch, 0, 10, base);
        hold(ch, 5, 10, base);
        tap(ch, [2], STEP);

        at(ch, base + STEP);
        tap(ch, [3], STEP);
        at(ch, base + STEP * 2);
        tap(ch, [1], STEP);
        at(ch, base + STEP * 3);
        tap(ch, [4], STEP);
        at(ch, base + STEP * 4);
        tap(ch, [1, 2], STEP);
        at(ch, base + STEP * 5);
        tap(ch, [3, 4], STEP);
        at(ch, base + 900);
        tap(ch, [2], STEP);
    }

    return ch;
}

/** 6K 纯 chordstream。 */
function c25_chordstream6k() {
    const ch = mk(6);
    seq(ch, [[0, 1], [2], [1, 2], [3], [2, 3], [4], [3, 4], [5], [4, 5], [0]]);
    seq(ch, [[0, 1, 2], [3], [1, 2, 3], [4], [2, 3, 4], [5], [0, 1, 5], [2]]);
    seq(ch, [[1, 2], [3, 4], [5, 0], [1, 3], [2, 4], [3, 5], [4, 0], [5, 1]]);
    return ch;
}

// ── 第二轮：补具体类型覆盖率（Density 的 JS/HS/DS/DCS/LCS、Coordination 的 Column Lock / Shield /
//    Release、Wildcard 的 Speedy WC、Chordstream 的 Handstream / Brackets / Chord Rolls）───────────
//
// ⚠️ 关键坑：`calculatePrimitives` 是拿 `chart.Notes[0]` 当 previousRow 再从 `slice(1)` 开始产原语的
//    —— 所以**第 0 行自己不是原语**。要命中「窗口第一行就是某形态」的匹配器，必须垫一个"暖场行"。

/** 7K LN 头型：DS / DCS / LCS Density。 */
function x26_ln_heads7k() {
    const ch = mk(7);
    lnHeads(ch, [
        [6],                                   // 暖场行（不产生原语）
        [0, 3], [1, 2], [0, 3], [1, 2],        // Double Stream / Dense Chordstream
        [4, 5], [3, 6], [2, 4], [1, 5],
        [0, 2, 6], [3], [0, 1, 5], [3],        // Dense / Light Chordstream
        [0, 2, 6], [1, 4, 5], [0, 2, 3], [1, 5, 6],
        [0, 2, 3], [4, 6], [0, 1, 5], [2, 3],
        [0, 1], [5, 6],
    ]);
    return ch;
}

/** 4K LN 头型：JS Density / HS Density（ModeTag 会是 LN，顺带覆盖 LN 那张倍率表）。 */
function x27_ln_heads4k() {
    const ch = mk(4);
    lnHeads(ch, [
        [3],
        [0, 1, 2], [3], [1, 2], [0, 3],        // HS Density
        [1, 2], [0], [2, 3], [1],              // JS Density
        [0, 2, 3], [1], [2, 3], [0, 1],        // HS Density
        [2, 3], [0], [1, 2, 3], [0],
        [1, 3], [0, 2],
    ]);
    return ch;
}

/** Coordination / Column Lock：0 列长条 + 1 列上 3 个 125ms 间隔的命中。 */
function x28_ln_columnlock4k() {
    const ch = mk(4);

    for (let seg = 0; seg < 5; seg += 1) {
        const base = seg * 625;
        holdMs(ch, 0, base, base + 500);
        tapAt(ch, [2], base);                  // 让这一行是 HB 行
        tapAt(ch, [1], base + 125);
        tapAt(ch, [1], base + 250);
        tapAt(ch, [1], base + 375);
    }

    return ch;
}

/** Coordination / Shield：普通键之后 100ms（< 0.25 拍）在同一列起长条头。 */
function x34_ln_shield4k() {
    const ch = mk(4);

    for (let i = 0; i < 10; i += 1) {
        const t = i * 400;
        tapAt(ch, [1], t);
        holdMs(ch, 1, t + 100, t + 300);
        tapAt(ch, [3], t + 200);
    }

    return ch;
}

/** Coordination / Release：4 条长条同时起、尾时间各差 125ms → 4 个「只有 1 个尾」的连续行。 */
function x35_ln_release4k() {
    const ch = mk(4);

    holdMs(ch, 0, 0, 1000);
    holdMs(ch, 1, 0, 1125);
    holdMs(ch, 2, 0, 1250);
    holdMs(ch, 3, 0, 1375);

    let t = 1500;

    for (let i = 0; i < 16; i += 1) {
        tapAt(ch, [i % 4], t);                 // 后面的普通键：把 LN% 压进 Mix 区间
        t += 125;
    }

    return ch;
}

/** Wildcard / Speedy WC：45ms 一行的 LN 头（MsPerBeat = 180 &lt;= 180 那一支）。 */
function x36_ln_speed4k() {
    const ch = mk(4, { timing: ["0,45,4,2,1,100,1,0"] });
    const cols = [0, 1, 2, 3];

    for (let i = 0; i < 96; i += 1)
        lnHeads(ch, [[cols[i % 4]]], 45);

    return ch;
}

/** Chordstream / Handstream（4K）：3 押之后连续三行无连点。 */
function x31_handstream4k() {
    const ch = mk(4);
    seq(ch, [
        [3],                                   // 暖场行
        [0, 1, 2], [3], [1, 2], [0, 3],
        [1, 2], [0, 3], [1, 2], [0, 3],
        [1], [2, 3], [0, 1], [2, 3],
        [0, 1], [2, 3], [0], [1, 2, 3],
        [0], [1, 3], [0, 2], [1, 3],
        [0, 2], [1, 3], [0, 1, 2], [3],
    ]);
    return ch;
}

/** Chordstream / Brackets（7K）：4 押 → 3 押（跨全键）→ 4 押，和 &gt; 9。 */
function x32_brackets7k() {
    const ch = mk(7);
    seq(ch, [
        [6],                                   // 暖场行
        [1, 2, 3, 4], [0, 5, 6], [1, 2, 3, 4], [0, 5, 6],
        [2, 3, 4, 5], [0, 1, 6], [2, 3, 4, 5], [0, 1, 6],
        [0, 2, 4, 6], [1, 3, 5], [0, 2, 4, 6], [1, 3, 5],
    ]);
    return ch;
}

/** Chordstream / Chord Rolls（7K）：双押整体单向跑。 */
function x33_chordroll7k() {
    const ch = mk(7);
    seq(ch, [
        [6, 5],                                // 暖场行
        [0, 1], [2, 3], [4, 5], [0, 1], [2, 3], [4, 5],
        [0, 1], [2, 3], [4, 5], [0, 1], [2, 3], [4, 5],
        [5, 6], [3, 4], [1, 2], [5, 6], [3, 4], [1, 2],
    ]);
    return ch;
}

/** Chordstream / Chord Rolls（6K —— 注意 "Chord Rolls" 只挂在 SPECIFIC_OTHER 上，4K/7K 的表里没有）。 */
function x37_chordroll6k() {
    const ch = mk(6);
    seq(ch, [
        [5, 4],                                // 暖场行
        [0, 1], [2, 3], [4, 5], [0, 1], [2, 3], [4, 5],
        [0, 1], [2, 3], [4, 5], [0, 1], [2, 3], [4, 5],
        [4, 5], [2, 3], [0, 1], [4, 5], [2, 3], [0, 1],
    ]);
    return ch;
}

/** 只有绿线、没有红线的谱面 → JS 抛 `Beatmap has no BPM points set`。 */
function x38_no_redline() {
    const ch = mk(4, { timing: ["500,-100,4,2,1,100,0,0", "1000,-50,4,2,1,100,0,0"] });
    seq(ch, [[0], [1], [2], [3], [2], [1]]);
    return ch;
}

/** 没有任何音描的谱面 → JS 抛 `Beatmap has no hitobjects after conversion`。 */
function x39_no_objects() {
    const ch = mk(4);
    return ch;
}

// ── 汇总 ────────────────────────────────────────────────────────────────────────

const charts = {
    "x01_stream4k": c01_stream4k,
    "x02_trill4k": c02_trill4k,
    "x03_roll4k": c03_roll4k,
    "x04_jacks4k": c04_jacks4k,
    "x05_jumpstream4k": c05_jumpstream4k,
    "x06_handstream4k": c06_handstream4k,
    "x07_jumptrill4k": c07_jumptrill4k,
    "x08_splittrill4k": c08_splittrill4k,
    "x09_quadstream4k": c09_quadstream4k,
    "x10_sparse4k": c10_sparse4k,
    "x11_ln4k": c11_ln4k,
    "x12_ln_inverse4k": c12_ln_inverse4k,
    "x13_sv4k": c13_sv4k,
    "x14_sv_extreme4k": c14_sv_extreme4k,
    "x15_sv_bpm_ratio4k": c15_sv_bpm_ratio4k,
    "x16_stacked4k": c16_stacked4k,
    "x17_stream5k": c17_stream5k,
    "x18_chords6k": c18_chords6k,
    "x19_stream7k": c19_stream7k,
    "x20_brackets7k": c20_brackets7k,
    "x21_chordroll7k": c21_chordroll7k,
    "x22_ln7k": c22_ln7k,
    "x23_ln5k": c23_ln5k,
    "x24_ln6k": c24_ln6k,
    "x25_chordstream6k": c25_chordstream6k,
    "x26_ln_heads7k": x26_ln_heads7k,
    "x27_ln_heads4k": x27_ln_heads4k,
    "x28_ln_columnlock4k": x28_ln_columnlock4k,
    "x31_handstream4k": x31_handstream4k,
    "x32_brackets7k": x32_brackets7k,
    "x33_chordroll7k": x33_chordroll7k,
    "x34_ln_shield4k": x34_ln_shield4k,
    "x35_ln_release4k": x35_ln_release4k,
    "x36_ln_speed4k": x36_ln_speed4k,
    "x37_chordroll6k": x37_chordroll6k,
    "x38_no_redline": x38_no_redline,
    "x39_no_objects": x39_no_objects,
};

fs.mkdirSync(outDir, { recursive: true });

for (const f of fs.readdirSync(outDir).filter((x) => x.endsWith(".osu")))
    fs.unlinkSync(path.join(outDir, f));

let n = 0;

for (const [name, fn] of Object.entries(charts)) {
    const ch = fn();
    fs.writeFileSync(path.join(outDir, name + ".osu"), render(ch), "utf8");
    n += 1;
}

console.log(`wrote ${n} charts → ${outDir}`);
