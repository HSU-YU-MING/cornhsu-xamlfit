// 寫一支合成字型（最小但合法的 sfnt），給 verify-cli.sh 跑 `fonts export` 用。
//
// 為什麼要有這支：`fonts export` 的成功路徑以前在 CLI 測試裡一次都沒跑過 —— 要跑就得有字型檔，
// 而系統字型（Segoe UI 等）的度量**不准進 repo**、在 Windows 上也不要去匯出它們。
// 這支字型是憑空組出來的：沒有任何字形輪廓，四個字符的寬度是寫死的數字，跟任何字型軟體都無關。
//
// 跟 tests/XamlFit.Tests/SyntheticFont.cs 的 Build() 同一個形狀（改一邊就改另一邊）：
// unitsPerEm=1000，字符 0=.notdef(500)、1='A'(600)、2='B'(700)、3='中'(1000)，cmap format 4。
//
// usage: node scripts/synthetic-font.mjs <out.ttf> [family name]
import { writeFileSync } from "node:fs";

const [out, family = "Synthetic Sans"] = process.argv.slice(2);
if (!out) {
  console.error("usage: node scripts/synthetic-font.mjs <out.ttf> [family name]");
  process.exit(2);
}

const u16 = (b, o, v) => b.writeUInt16BE(v & 0xffff, o);
const u32 = (b, o, v) => b.writeUInt32BE(v >>> 0, o);

const head = Buffer.alloc(54);
u32(head, 0, 0x00010000);
u32(head, 12, 0x5f0f3cf5);
u16(head, 18, 1000);

const maxp = Buffer.alloc(6);
u32(maxp, 0, 0x00010000);
u16(maxp, 4, 4);

const hhea = Buffer.alloc(36);
u32(hhea, 0, 0x00010000);
u16(hhea, 4, 800);
u16(hhea, 6, -200);
u16(hhea, 34, 4);

const hmtx = Buffer.alloc(16);
[500, 600, 700, 1000].forEach((adv, i) => u16(hmtx, i * 4, adv));

function cmapFormat4() {
  const starts = [0x41, 0x4e2d, 0xffff];
  const ends = [0x42, 0x4e2d, 0xffff];
  const deltas = [1 - 0x41, 3 - 0x4e2d, 1];
  const seg = starts.length;
  const sub = Buffer.alloc(14 + seg * 8 + 2);
  u16(sub, 0, 4);
  u16(sub, 2, sub.length);
  u16(sub, 6, seg * 2);
  for (let i = 0; i < seg; i++) u16(sub, 14 + i * 2, ends[i]);
  for (let i = 0; i < seg; i++) u16(sub, 16 + seg * 2 + i * 2, starts[i]);
  for (let i = 0; i < seg; i++) u16(sub, 16 + seg * 4 + i * 2, deltas[i]);
  const table = Buffer.alloc(12 + sub.length);
  u16(table, 2, 1);
  u16(table, 4, 3);
  u16(table, 6, 1);
  u32(table, 8, 12);
  sub.copy(table, 12);
  return table;
}

const os2 = Buffer.alloc(78);
u16(os2, 0, 1);
u16(os2, 4, 400);
u16(os2, 6, 5);

function nameTable(names) {
  const strings = names.map(([, v]) => Buffer.from(v, "utf16le").swap16());
  const storage = 6 + names.length * 12;
  const table = Buffer.alloc(storage + strings.reduce((n, s) => n + s.length, 0));
  u16(table, 2, names.length);
  u16(table, 4, storage);
  let off = 0;
  names.forEach(([id], i) => {
    const o = 6 + i * 12;
    u16(table, o, 3);
    u16(table, o + 2, 1);
    u16(table, o + 4, 0x0409);
    u16(table, o + 6, id);
    u16(table, o + 8, strings[i].length);
    u16(table, o + 10, off);
    strings[i].copy(table, storage + off);
    off += strings[i].length;
  });
  return table;
}

const tables = [
  ["OS/2", os2], ["cmap", cmapFormat4()], ["head", head], ["hhea", hhea],
  ["hmtx", hmtx], ["maxp", maxp], ["name", nameTable([[1, family], [2, "Regular"]])],
].sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0));

const align4 = (n) => (n + 3) & ~3;
const dirSize = 12 + tables.length * 16;
const buf = Buffer.alloc(dirSize + tables.reduce((n, [, d]) => n + align4(d.length), 0));
u32(buf, 0, 0x00010000);
u16(buf, 4, tables.length);
let offset = dirSize;
tables.forEach(([tag, data], i) => {
  const rec = 12 + i * 16;
  buf.write(tag, rec, "ascii");
  u32(buf, rec + 8, offset);
  u32(buf, rec + 12, data.length);
  data.copy(buf, offset);
  offset += align4(data.length);
});
writeFileSync(out, buf);
