// 把一輪語料重跑的數字凍進版控，或跟凍住的比對。
//
//   node scripts/corpus-freeze.mjs <輸出目錄>            # 比對（預設）
//   node scripts/corpus-freeze.mjs <輸出目錄> --update   # 看過差異之後重貼
//
// 兩張表：
//   docs/corpus.tsv          每個專案一列：檔數與六種文字位置的分類、退出碼
//   docs/corpus-reasons.tsv  每一種「卡住」的理由一列：幾個位置、幾個專案
//
// ⚠ 為什麼要第二張表：第一張只有「卡住幾個位置」一個數字，而卡住的理由有兩百多種。
//   兩種理由一增一減、總數不變的時候第一張表會照實說「沒有漂移」，而那正好是
//   「工具沒看到」那一半改掉了的樣子 —— 憲法第 2 條要分開的就是這一半。
//
// ⚠ 判定本身不在這兩張表裡（像素、finding 都沒有）。度量是合成的，像素是編的，
//   凍它只會凍出一個看起來很精確的謊。見 scripts/corpus-run.sh 的開頭。
//
// 退出碼：0 = 一樣、1 = 有漂移或有列沒比到、2 = 跑不起來（標頭對不上、還沒填過、少報告）。
// 跟 diff 一樣：1 不是「壞掉」，是「有東西變了，去看」。
//
// ⚠ CI 跑不了這一段（要 55 個 clone 跟網路），所以它只能擋在 RELEASING.md 上 ——
//   漏跑不會有任何紅燈，只會讓版控裡的數字停在舊的。

import fs from 'node:fs';
import path from 'node:path';

const TSV = 'docs/corpus.tsv';
const REASONS = 'docs/corpus-reasons.tsv';
const KEYS = ['name', 'repository', 'commit'];                      // 語料的定義，腳本一個字都不碰
const NUMS = ['files', 'parseErrors', 'textSites', 'localizable', 'measured',
  'blocked', 'noLimit', 'inTemplate', 'symbolOnly', 'drawnByWindows', 'exit'];
const COLUMNS = [...KEYS, ...NUMS];
const REASON_COLUMNS = ['reason', 'sites', 'projects'];

const [dir, ...rest] = process.argv.slice(2);
const update = rest.includes('--update');
if (!dir) { console.error('用法：node scripts/corpus-freeze.mjs <輸出目錄> [--update]'); process.exit(2); }
if (!fs.existsSync(dir)) { console.error(`讀不到 ${dir}`); process.exit(2); }

const readRows = (file, columns) => {
  const lines = fs.readFileSync(file, 'utf8').replace(/\r/g, '').split('\n').filter(l => l.length);
  const header = lines[0].split('\t');
  return { header, rows: lines.slice(1).map(l => l.split('\t')), columns };
};

// ---- 這一輪量到什麼 ----
const measure = name => {
  const f = path.join(dir, name + '.json');
  if (!fs.existsSync(f)) return null;
  const j = JSON.parse(fs.readFileSync(f, 'utf8')), s = j.summary;
  if (j.exitCode === undefined) {
    // ⚠ 這是「跑不起來」不是「有漂移」，所以 exit 2。丟例外的話 node 會回 1，
    //   而 1 的意思是「有東西變了，去看」—— 把一份舊報告讀成一次漂移，正好是假訊號。
    console.error(`${f} 沒有 exitCode —— 它是 0.14 之後的報告才有的欄位，用新版重跑一次`);
    process.exit(2);
  }
  const m = {
    files: s.files, parseErrors: s.parseErrors, textSites: s.textSites,
    localizable: s.localizableSites, measured: s.measuredSites, blocked: s.blockedSites,
    noLimit: s.noDeclaredLimitSites, inTemplate: s.inTemplateSites,
    symbolOnly: s.symbolOnlySites, drawnByWindows: s.drawnByWindowsSites, exit: j.exitCode,
  };
  // ⚠ 每一格都要是數字（2026-12-24 稽核）。報告的欄位改名之後這裡拿到 undefined，
  //   比對模式報成「漂移 92 → undefined」、--update 把字串 "undefined" 寫進版控的表 —— 兩種都不會擋。
  //   跟上面少 exitCode 同一類：是「跑不起來」，exit 2，點名是哪一格。
  const bad = Object.entries(m).filter(([, v]) => !Number.isInteger(v));
  if (bad.length) {
    console.error(`${f} 的 summary 少了數字欄或不是整數：${bad.map(([k, v]) => `${k}=${JSON.stringify(v)}`).join(', ')}` +
      ' —— 報告的欄位改名了的話，連這支腳本的對照一起改');
    process.exit(2);
  }
  return m;
};

// ---- 第一張表 ----
const { header, rows } = readRows(TSV, COLUMNS);
const old3 = header.length === KEYS.length && header.every((h, i) => h === KEYS[i]);
const nowAll = header.length === COLUMNS.length && header.every((h, i) => h === COLUMNS[i]);
if (!old3 && !nowAll) {
  console.error(`${TSV} 的標頭對不上\n  預期: ${COLUMNS.join('\t')}\n  拿到: ${header.join('\t')}`);
  process.exit(2);
}
const filled = rows.length > 0 && rows[0].length === COLUMNS.length;
if (!update && !filled) {
  console.error(`${TSV} 還沒有數字欄，先跑一次 --update`);
  process.exit(2);
}

const drift = [];
const missing = [];
const out = [];
for (const r of rows) {
  const name = r[0];
  const m = measure(name);
  if (!m) { missing.push(name); out.push(r.join('\t')); continue; }
  if (filled) {
    for (let i = 0; i < NUMS.length; i++) {
      const was = r[KEYS.length + i], now = String(m[NUMS[i]]);
      if (was !== now) drift.push(`${name}: ${NUMS[i]} ${was} → ${now}`);
    }
  }
  out.push([...r.slice(0, KEYS.length), ...NUMS.map(k => m[k])].join('\t'));
}
const extra = fs.readdirSync(dir).filter(f => f.endsWith('.json'))
  .map(f => f.replace('.json', '')).filter(n => !rows.some(r => r[0] === n));

// ---- 第二張表：卡住的理由 ----
const reasonSites = new Map(), reasonProjects = new Map();
for (const r of rows) {
  const f = path.join(dir, r[0] + '.json');
  if (!fs.existsSync(f)) continue;
  for (const x of JSON.parse(fs.readFileSync(f, 'utf8')).summary.blockedReasons ?? []) {
    if (typeof x.reason !== 'string' || !Number.isInteger(x.sites)) {
      console.error(`${f} 的 blockedReasons 有一筆不是 {reason: 字串, sites: 整數}：${JSON.stringify(x)}`);
      process.exit(2);
    }
    // ⚠ 理由裡有 tab 的話整張表會錯位。現在沒有，但這是資料不是常數 —— 擋在這裡。
    const reason = x.reason.replace(/\t/g, ' ');
    reasonSites.set(reason, (reasonSites.get(reason) ?? 0) + x.sites);
    reasonProjects.set(reason, (reasonProjects.get(reason) ?? 0) + 1);
  }
}
const nowReasons = [...reasonSites.keys()].sort()
  .map(r => [r, String(reasonSites.get(r)), String(reasonProjects.get(r))]);

const reasonDrift = [];
let haveReasons = fs.existsSync(REASONS);
if (haveReasons) {
  const { header: rh, rows: rr } = readRows(REASONS, REASON_COLUMNS);
  if (rh.length !== REASON_COLUMNS.length || !rh.every((h, i) => h === REASON_COLUMNS[i])) {
    console.error(`${REASONS} 的標頭對不上\n  預期: ${REASON_COLUMNS.join('\t')}\n  拿到: ${rh.join('\t')}`);
    process.exit(2);
  }
  if (missing.length === 0) {
    const was = new Map(rr.map(r => [r[0], [r[1], r[2]]]));
    const now = new Map(nowReasons.map(r => [r[0], [r[1], r[2]]]));
    for (const [r, [s, p]] of was) {
      if (!now.has(r)) reasonDrift.push(`理由不見了："${r}"（本來 ${s} 個位置、${p} 個專案）`);
      else if (now.get(r)[0] !== s || now.get(r)[1] !== p)
        reasonDrift.push(`"${r}": 位置 ${s} → ${now.get(r)[0]}、專案 ${p} → ${now.get(r)[1]}`);
    }
    for (const [r, [s, p]] of now)
      if (!was.has(r)) reasonDrift.push(`新的理由："${r}"（${s} 個位置、${p} 個專案）`);
  }
} else if (!update) {
  console.error(`${REASONS} 還不存在，先跑一次 --update`);
  process.exit(2);
}

// ---- 報告 ----
for (const l of drift) console.log(`  ${l}`);
for (const l of reasonDrift) console.log(`  ${l}`);
if (missing.length) console.log(`  這一輪少了 ${missing.length} 份報告，那幾列沒比到：${missing.join(', ')}`);
if (extra.length) console.log(`  輸出目錄多出表上沒有的 ${extra.length} 份報告（沒比對）：${extra.join(', ')}`);

if (update) {
  // ⚠ 少報告就拒絕重貼。照貼下去的話那幾列會留著上一輪的數字，而表看起來是滿的 ——
  //   「這一列從來沒量過」跟「這一列量過而且沒變」長得一模一樣。
  if (missing.length) {
    console.error(`這一輪少了 ${missing.length} 份報告，拒絕重貼：${missing.join(', ')}`);
    process.exit(2);
  }
  fs.writeFileSync(TSV, [COLUMNS.join('\t'), ...out].join('\n') + '\n');
  fs.writeFileSync(REASONS, [REASON_COLUMNS.join('\t'), ...nowReasons.map(r => r.join('\t'))].join('\n') + '\n');
  const sum = k => out.reduce((a, l) => a + Number(l.split('\t')[KEYS.length + NUMS.indexOf(k)]), 0);
  const exits = new Map();
  for (const l of out) { const e = l.split('\t')[COLUMNS.length - 1]; exits.set(e, (exits.get(e) ?? 0) + 1); }
  console.log(`寫好 ${out.length} 列 / XAML 檔 ${sum('files')}（解析失敗 ${sum('parseErrors')}）`);
  console.log(`  文字位置 ${sum('textSites')}、可在地化 ${sum('localizable')}`);
  console.log(`  量得出來 ${sum('measured')}、卡住 ${sum('blocked')}、沒有上界 ${sum('noLimit')}、` +
    `在範本裡 ${sum('inTemplate')}、純符號 ${sum('symbolOnly')}、Windows 畫的 ${sum('drawnByWindows')}`);
  console.log(`  解析率合計 ${(100 * sum('measured') / (sum('measured') + sum('blocked'))).toFixed(1)}%`);
  console.log(`  卡住的理由 ${nowReasons.length} 種`);
  console.log(`  退出碼分佈: ${[...exits].sort().map(([e, n]) => `exit ${e} × ${n}`).join('、')}`);
  process.exit(0);
}

console.log(`${rows.length} 列：${drift.length} 個數字漂移、${reasonDrift.length} 條理由漂移、${missing.length} 列沒比到`);
process.exit(drift.length + reasonDrift.length + missing.length === 0 ? 0 : 1);
