// 用法：node compare.cjs <fitdesktop 寫的 chrome.json> [../../src/XamlFit.Core/avalonia-fluent-chrome.json]
// 拿真視窗量的外框表跟 repo 裡（headless 產生的）那份比：每個控制項的 chromeWidth／minWidth、scrollBarWidth、windowFrame、headers。
// 說明文字、generatedOn、dotnet 版本不比。全部相同 exit 0，有差異逐項印出來、exit 1。
const fs = require("fs");
const path = require("path");
const [, , got, want = path.join(__dirname, "../../src/XamlFit.Core/avalonia-fluent-chrome.json")] = process.argv;
if (!got) { console.error("usage: node compare.cjs <chrome.json> [committed table]"); process.exit(2); }
const a = JSON.parse(fs.readFileSync(want, "utf8")), b = JSON.parse(fs.readFileSync(got, "utf8"));
const diff = [];
for (const k of new Set([...Object.keys(a.controls), ...Object.keys(b.controls)])) {
  const x = a.controls[k], y = b.controls[k];
  if (!x || !y) { diff.push(`${k}: only in ${x ? "committed" : "desktop"}`); continue; }
  for (const f of ["chromeWidth", "minWidth"]) if (x[f] !== y[f]) diff.push(`${k}.${f}: committed ${x[f]} desktop ${y[f]}`);
}
for (const f of ["scrollBarWidth", "windowFrame", "windowFrameThreeD"]) if (a[f] !== b[f]) diff.push(`${f}: committed ${a[f]} desktop ${b[f]}`);
for (const k of Object.keys(a.headers ?? {})) if (a.headers[k] !== b.headers?.[k]) diff.push(`headers.${k}: committed ${a.headers[k]} desktop ${b.headers?.[k]}`);
console.log(diff.length ? diff.join("\n") : `all ${Object.keys(a.controls).length} controls, scrollBarWidth, windowFrame and headers match`);
process.exit(diff.length ? 1 : 0);
