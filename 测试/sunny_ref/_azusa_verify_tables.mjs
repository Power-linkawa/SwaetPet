// 临时脚本（_azusa_ 前缀）：**校验** SwaetPet\DanielIntervals.cs 里的区间表体和原版 JS
// 的 js/estimator/intervals/*.js 逐行一致（数值 + 标签），行数也要一样。
//
// 这份表当初是从 JS 抽出来的；以后要是有人动过 DanielIntervals.cs（或 JS 那边升级了表），
// 用这个脚本能在 1 秒内查出是哪一行偏了 —— 别只靠肉眼看。
//
// 用法：node _azusa_verify_tables.mjs
import fs from "node:fs";
const { rc4K } = await import("./counter/js/estimator/intervals/4k-rc.js");
const { rcExt4K } = await import("./counter/js/estimator/intervals/4k-rc-ext.js");
const { ln4K } = await import("./counter/js/estimator/intervals/4k-ln.js");
const { lnExt4K } = await import("./counter/js/estimator/intervals/4k-ln-ext.js");
const { rc6K } = await import("./counter/js/estimator/intervals/6k-rc.js");
const { ln6K } = await import("./counter/js/estimator/intervals/6k-ln.js");
const { rc7K } = await import("./counter/js/estimator/intervals/7k-rc.js");
const { rcExt7K } = await import("./counter/js/estimator/intervals/7k-rc-ext.js");
const { ln7K } = await import("./counter/js/estimator/intervals/7k-ln.js");
const { rc10K } = await import("./counter/js/estimator/intervals/10k-rc.js");
const tables = { rc4K, rcExt4K, ln4K, lnExt4K, rc6K, ln6K, rc7K, rcExt7K, ln7K, rc10K };
const cs = fs.readFileSync("../../SwaetPet/DanielIntervals.cs", "utf8");
let bad = 0, checked = 0;
for (const [name, table] of Object.entries(tables)) {
  const start = cs.indexOf(`object[][] ${name} =`);
  if (start < 0) { console.log(`MISSING ${name}`); bad++; continue; }
  const end = cs.indexOf("};", start);
  const block = cs.slice(start, end);
  const rows = [...block.matchAll(/new object\[\] \{ ([\d.]+), ([\d.]+), "([^"]*)" \}/g)];
  if (rows.length !== table.length) { console.log(`${name}: row count ${rows.length} vs ${table.length}`); bad++; }
  for (let i = 0; i < table.length; i++) {
    const [lo, hi, label] = table[i];
    const r = rows[i];
    if (!r) { console.log(`${name}[${i}] missing`); bad++; continue; }
    checked++;
    if (Number(r[1]) !== lo || Number(r[2]) !== hi || r[3] !== label) {
      console.log(`${name}[${i}] MISMATCH: js=[${lo},${hi},"${label}"] cs=[${r[1]},${r[2]},"${r[3]}"]`);
      bad++;
    }
  }
  console.log(`${name}: ${table.length} rows, first=[${table[0]}] last=[${table[table.length-1]}] -> OK`);
}
console.log(`checked ${checked} rows, ${bad} problems`);
