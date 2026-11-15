// 临时脚本（_azusa_ 前缀）：**校验** SwaetPet\AzusaDiff.cs 里的三张标定表
// （AZUSA_CALIBRATION_LOW_BLOCKS / _HIGH_BLOCKS / AZUSA_ISOTONIC_POINTS）和几个标量常数
// 跟原版 JS 的 azusaEstimator.js 逐个数一致（不是靠肉眼核对首尾几行）。
//
// 用法：node _azusa_verify_consts.mjs
import fs from "node:fs";
const js = fs.readFileSync("./counter/js/estimator/azusaEstimator.js", "utf8");
const cs = fs.readFileSync("../../SwaetPet/AzusaDiff.cs", "utf8");

function grab(src, name, openCh, closeCh) {
  const start = src.indexOf(name);
  if (start < 0) return null;
  const open = src.indexOf(openCh, start);
  let depth = 0, i = open;
  for (; i < src.length; i++) {
    if (src[i] === openCh) depth++;
    else if (src[i] === closeCh) { depth--; if (depth === 0) { i++; break; } }
  }
  return src.slice(open, i);
}

const nums = (s) => (s.match(/-?\d+\.?\d*(?:e-?\d+)?/gi) || []).map(Number);

const pairs = [
  ["AZUSA_CALIBRATION_LOW_BLOCKS", "azusa_calibration_low_blocks"],
  ["AZUSA_CALIBRATION_HIGH_BLOCKS", "azusa_calibration_high_blocks"],
  ["AZUSA_ISOTONIC_POINTS", "azusa_isotonic_points"],
];

let bad = 0;
for (const [jsName, csName] of pairs) {
  const a = nums(grab(js, jsName, "[", "]"));
  const b = nums(grab(cs, csName, "{", "}"));
  if (a.length !== b.length) { console.log(`${jsName}: length ${a.length} vs ${b.length}`); bad++; continue; }
  let diff = 0;
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) { if (diff < 5) console.log(`  ${jsName}[${i}] ${a[i]} vs ${b[i]}`); diff++; }
  console.log(`${jsName}: ${a.length} numbers, ${diff} mismatch`);
  bad += diff;
}

for (const [j, c] of [["[140, 280, 560, 980]", "{ 140, 280, 560, 980 }"], ["[0.34, 0.30, 0.22, 0.14]", "{ 0.34, 0.30, 0.22, 0.14 }"]]) {
  console.log(`${js.includes(j) && cs.includes(c) ? "OK " : "?? "} ${j}`);
}
console.log(bad === 0 ? "ALL THREE CALIBRATION TABLES MATCH EXACTLY" : `${bad} MISMATCHES`);
