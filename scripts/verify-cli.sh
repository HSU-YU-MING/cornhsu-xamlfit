#!/usr/bin/env bash
# CLI 煙霧測試：每一條指令路徑至少被執行一次，並斷言退出碼。
#
# 為什麼需要這個：單元測試測得到 Core，測不到「旗標有沒有接線」。
# 實查到的兩個洞都只有真的跑才看得到：
#   - `--pseudo` 對資源引用的字串一筆都量不到（量了 0 筆還回 exit 0 說「沒問題」）
#   - 設定檔在必填參數檢查之後才套用，於是設定檔裡的 resx 永遠不生效
# 兩個都是「已出貨但沒人跑過」。

set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

TMP="${TMPDIR:-/tmp}/xamlfit-cli-$$"
mkdir -p "$TMP"
trap 'rm -rf "$TMP"' EXIT

CLI=(dotnet run --project src/XamlFit.Cli -c Release --no-build --)
DEMO=samples/demo
RESX=samples/demo/Resources

fail=0

# run <預期退出碼> <說明> <參數...>
run() {
  local want="$1" what="$2"; shift 2
  "${CLI[@]}" "$@" >"$TMP/out" 2>&1
  local got=$?
  if [ "$got" != "$want" ]; then
    echo "FAIL: $what — expected exit $want, got $got"
    sed 's/^/       /' "$TMP/out" | tail -5
    fail=1
  else
    echo "ok: $what (exit $got)"
  fi
}

# ===== 基本 =====
run 0 "--version"                  --version
run 0 "--help"                     --help
run 2 "no arguments"
run 2 "unknown command"            frobnicate
run 2 "unknown flag"               budget "$DEMO" --nope

# ===== fonts =====
run 0 "fonts list"                 fonts list --metrics "$DEMO/xamlfit.fonts.json"
run 2 "fonts list, missing file"   fonts list --metrics "$TMP/nope.json"
run 2 "fonts, unknown subcommand"  fonts frobnicate

# ===== budget（匯出，不擋門）=====
run 0 "budget"                     budget "$DEMO"
run 0 "budget --csv"               budget "$DEMO" --csv "$TMP/b.csv"
run 0 "budget --json"              budget "$DEMO" --json "$TMP/b.json"
run 0 "budget --csv-raw"           budget "$DEMO" --csv-raw --csv "$TMP/raw.csv"
run 0 "budget --sites"             budget "$DEMO" --sites "$TMP/sites.csv"
run 0 "budget --assume-default-theme" budget "$DEMO" --assume-default-theme
run 0 "budget --assume-window-min-width" budget "$DEMO" --assume-window-min-width
run 0 "budget --popup-max-width 400" budget "$DEMO" --popup-max-width 400
run 2 "budget --popup-max-width 0 (rejected)" budget "$DEMO" --popup-max-width 0
run 0 "budget --source-culture"    budget "$DEMO" --source-culture de
run 2 "budget, missing directory"  budget "$TMP/nope"
# 明確指定的度量檔不存在：不能默默退回去用預設檔名的那一份
run 2 "budget, --metrics not found" budget "$DEMO" --metrics "$TMP/nope.fonts.json"
# 輸出檔寫不進去（路徑的上一層是一個檔案）：要是 exit 2 加一句話，不是堆疊追蹤
printf 'x' > "$TMP/afile"
run 2 "budget, output path not writable" budget "$DEMO" --json "$TMP/afile/out.json"
run 3 "budget, nothing to scan"    budget "$TMP"

# ===== check（閘門）=====
run 1 "check --resx"               check "$DEMO" --resx "$RESX"
# GitHub Action 把路徑放在 -- 後面；路徑看起來像旗標時不能被當成旗標（印版本、exit 0、什麼都沒稽核）
run 1 "check, path after --"       check --resx "$RESX" -- "$DEMO"
run 2 "check, path looks like a flag" check --version
run 2 "check, two paths after --"  check -- "$DEMO" "$DEMO"
run 1 "check --fail-on warn"       check "$DEMO" --resx "$RESX" --fail-on warn
run 1 "check --culture de"         check "$DEMO" --resx "$RESX" --culture de
# 指定了一個沒有字串表的語言是輸入錯誤，不是「結果不可信」
run 2 "check, culture with no data" check "$DEMO" --resx "$RESX" --culture xx
# --pseudo 靠中性語言的字串當來源；--culture 的篩選不能把它一起濾掉
run 0 "check --pseudo --culture de" check "$DEMO" --pseudo --resx "$RESX" --culture de
run 0 "check --source-only"         check "$DEMO" --source-only --resx "$RESX"
run 2 "check --source-only --pseudo" check "$DEMO" --source-only --pseudo
# 別的子指令的旗標：寫了以為有生效最糟（check --sites 曾經照收、什麼都沒寫）
run 2 "check --sites (budget-only flag)" check "$DEMO" --sites "$TMP/x.csv"
run 2 "budget --pseudo (check-only flag)" budget "$DEMO" --pseudo
run 2 "check, --resx is not a directory" check "$DEMO" --resx "$TMP/nope"
run 1 "check --sarif"              check "$DEMO" --resx "$RESX" --sarif "$TMP/c.sarif"
run 1 "check --md"                 check "$DEMO" --resx "$RESX" --md "$TMP/c.md"
run 2 "budget --md (check only)"    budget "$DEMO" --md "$TMP/b.md"
run 1 "check --msbuild"            check "$DEMO" --resx "$RESX" --msbuild
run 2 "check, bad --fail-on"       check "$DEMO" --resx "$RESX" --fail-on sideways
run 2 "check, non-numeric --margin" check "$DEMO" --resx "$RESX" --margin abc

# --pseudo 永遠不擋 build（它報的是風險不是事實）
run 0 "check --pseudo"             check "$DEMO" --pseudo --resx "$RESX"

# ⚠ 量到 0 筆一定不能是 exit 0：那等於在什麼都沒看的情況下說「沒問題」
mkdir -p "$TMP/nosource"
cp "$DEMO/xamlfit.fonts.json" "$TMP/nosource/"
cat > "$TMP/nosource/Main.xaml" <<'XEOF'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:p="clr-namespace:Demo.Resources" Width="400">
  <TextBlock Width="90" Text="{x:Static p:Strings.Save}"/>
</Window>
XEOF
run 3 "check --pseudo with no source strings" check "$TMP/nosource" --pseudo

# ===== baseline 的來回 =====
run 0 "check --write-baseline"     check "$DEMO" --resx "$RESX" --write-baseline "$TMP/bl.json"
run 0 "check --baseline absorbs known debt" check "$DEMO" --resx "$RESX" --baseline "$TMP/bl.json"
run 2 "check, missing baseline"    check "$DEMO" --resx "$RESX" --baseline "$TMP/nope.json"

# ===== 路徑篩選（四件套對齊） =====
run 1 "--only one file"            check "$DEMO" --resx "$RESX" --only MainWindow.xaml
run 3 "--only a file with no text" check "$DEMO" --resx "$RESX" --only AboutPanel.xaml
run 2 "--only matches nothing"     check "$DEMO" --resx "$RESX" --only Nope.xaml
run 2 "--only needs a value"       check "$DEMO" --resx "$RESX" --only
run 1 "--exclude drops a file"     check "$DEMO" --resx "$RESX" --exclude AboutPanel
run 2 "--exclude needs a value"    check "$DEMO" --resx "$RESX" --exclude
run 2 "--only is not a screen option" screen --screen x.json --only MainWindow.xaml
run 2 "resources --exclude needs a value" resources samples/resx-only/restored --exclude

# ===== config =====
printf '{ "defaultFontSizes": 12 }' > "$TMP/bad.json"
run 2 "config, misspelled property" check "$DEMO" --resx "$RESX" --config "$TMP/bad.json"
printf '{ "marginPercent": 500 }' > "$TMP/range.json"
run 2 "config, out of range"       check "$DEMO" --resx "$RESX" --config "$TMP/range.json"
run 2 "config, missing file"       check "$DEMO" --resx "$RESX" --config "$TMP/nope.json"
printf '{ "chrome": { "ui:Card": 16 } }' > "$TMP/chrome.json"
run 2 "config, chrome key with a prefix" check "$DEMO" --resx "$RESX" --config "$TMP/chrome.json"
printf '{ "chrome": { "Card": 16 }, "treatAs": { "GridEx": "Grid" }, "absentFonts": ["Nope"], "defaultFontByCulture": { "de": "XamlFit Demo Sans" }, "defaultFontFamily": "XamlFit Demo Sans" }' > "$TMP/full.json"
run 1 "config, every new key accepted" check "$DEMO" --resx "$RESX" --config "$TMP/full.json"

# 設定檔提供 resx：⚠ 設定檔要在必填參數檢查之前套用，否則這一條會是 exit 2
run 1 "config supplies resx"       check "$DEMO"

# ===== resources（純 .resx 閘門）=====
expect_output() {
  if ! grep -Fq -- "$1" "$TMP/out"; then
    echo "FAIL: expected diagnostic: $1"
    cat "$TMP/out"
    fail=1
  fi
}

RESOURCES=samples/resx-only
run 1 "resources, missing key at warn gate" resources "$RESOURCES/missing-ja" --fail-on warn
expect_output 'warn missing-translation [ja] Strings.resx:3  Save'
run 0 "resources, missing key at default gate" resources "$RESOURCES/missing-ja"
expect_output 'warn missing-translation [ja] Strings.resx:3  Save'
run 0 "resources, restored" resources "$RESOURCES/restored" --fail-on warn
run 3 "check, resources without XAML still untrustworthy" check "$RESOURCES/restored" --resx "$RESOURCES/restored" --metrics "$DEMO/xamlfit.fonts.json"
run 2 "resources, layout-only option" resources "$RESOURCES/restored" --metrics "$DEMO/xamlfit.fonts.json"

mkdir -p "$TMP/resource-input/loc" "$TMP/resource-empty" "$TMP/resource-orphan"
cp "$RESOURCES/restored/Strings.resx" "$TMP/resource-input/loc/"
printf '%s\n' '{"cultures":["ja"],"resx":["loc"]}' > "$TMP/resource-input/xamlfit.config.json"
run 1 "resources, config expects missing Japanese file" resources "$TMP/resource-input" --fail-on warn
expect_output 'warn missing-resource-file [ja] loc/Strings.resx'
run 0 "resources, missing file at default gate" resources "$TMP/resource-input"
expect_output 'warn missing-resource-file [ja] loc/Strings.resx'
run 1 "resources, CLI culture overrides config" resources "$TMP/resource-input" --culture de --fail-on warn
expect_output 'warn missing-resource-file [de] loc/Strings.resx'

printf '%s\n' '<root><data' > "$TMP/resource-input/loc/Strings.ja.resx"
run 2 "resources, malformed Japanese file" resources "$TMP/resource-input" --fail-on warn
expect_output 'input error: loc/Strings.ja.resx: cannot read .resx file'
cp "$RESOURCES/restored/Strings.ja.resx" "$TMP/resource-orphan/"
run 3 "resources, unpaired family" resources "$TMP/resource-orphan"
expect_output 'result not trustworthy: Strings: cannot pair resource family'
printf '%s\n' '{"resx":["resource-empty","resource-input/loc"]}' > "$TMP/resource-paths.json"
cp "$RESOURCES/restored/Strings.ja.resx" "$TMP/resource-input/loc/"
run 3 "resources, explicit resource directory contains no files" resources "$TMP" --config "$TMP/resource-paths.json"
expect_output 'result not trustworthy: resource-empty: no .resx files found'

printf '%s\n' '<root><data name="Count"><value>{0} of {1}</value></data></root>' > "$TMP/resource-input/loc/Strings.resx"
printf '%s\n' '<root><data name="Count"><value>{1} / {0}</value></data></root>' > "$TMP/resource-input/loc/Strings.ja.resx"
run 0 "resources, reordered placeholders" resources "$TMP/resource-input" --fail-on warn
printf '%s\n' '<root><data name="Count"><value>{0}</value></data></root>' > "$TMP/resource-input/loc/Strings.ja.resx"
run 0 "resources, dropped placeholder at default gate" resources "$TMP/resource-input"
expect_output 'warn placeholder-mismatch [ja] loc/Strings.ja.resx:1  Count'
printf '%s\n' '<root><data name="Count"><value>{2} / {0}</value></data></root>' > "$TMP/resource-input/loc/Strings.ja.resx"
run 1 "resources, out-of-range placeholder at default gate" resources "$TMP/resource-input"
expect_output 'fail placeholder-mismatch [ja] loc/Strings.ja.resx:1  Count'


# ===== screen（讀畫面量測，不開 App）=====
# ⚠ 這一段的重點全在「不可信」跟「沒問題」要分得開：三個共用樣本在這裡是 exit 3，
#   不是 exit 0。原因是它們的 requiredWidth 是合成的、這支工具重算不出來，所以它拒絕
#   替匯出端背書。拿掉這幾條、或把它們改成預期 0，就是把憲法第 2 條關掉。
SHARED=samples/shared-screens
mkdir -p "$TMP/screen"
node -e '
  const fs = require("fs");
  const d = JSON.parse(fs.readFileSync(process.argv[1], "utf8"));
  fs.writeFileSync(process.argv[2], JSON.stringify(d.fingerprint));
  d.fingerprint.appCommit = "9".repeat(40);
  fs.writeFileSync(process.argv[3], JSON.stringify(d.fingerprint));
' "$SHARED/pass.json" "$TMP/screen/fp.json" "$TMP/screen/fp-other.json"
printf 'not json' > "$TMP/screen/broken.json"

FP=(--expect-fingerprint "$TMP/screen/fp.json" --expectations "$SHARED/expectations.json")

run 2 "screen, no --screen at all" screen "${FP[@]}"
run 2 "screen, no scenario list" screen --screen "$SHARED/pass.json" --expect-fingerprint "$TMP/screen/fp.json"
run 2 "screen, no fingerprint to check against" screen --screen "$SHARED/pass.json" --expectations "$SHARED/expectations.json"
run 2 "screen, a project root instead of screen data" screen "$DEMO" "${FP[@]}"
run 2 "screen, the same recording twice" screen --screen "$SHARED/pass.json" --screen "$SHARED/pass.json" "${FP[@]}"
run 2 "screen, recording that is not JSON" screen --screen "$TMP/screen/broken.json" "${FP[@]}"
run 2 "screen, recording that is not there" screen --screen "$TMP/screen/absent.json" "${FP[@]}"
run 2 "screen, tolerance out of range" screen --screen "$SHARED/pass.json" "${FP[@]}" --tolerance 500

run 3 "screen, fingerprint does not match the recording" screen --screen "$SHARED/pass.json" \
  --expect-fingerprint "$TMP/screen/fp-other.json" --expectations "$SHARED/expectations.json"
expect_output 'fingerprint'

run 1 "screen, text clipped where the scenario list forbids it" screen --screen "$SHARED/violation.json" "${FP[@]}"
expect_output 'text-clipped'

run 3 "screen, nothing decided is not a pass" screen --screen "$SHARED/missing.json" "${FP[@]}"
expect_output 'no-text-section'

# 匯出端說裝得下、這支工具對不了帳（樣本的字型不在度量檔裡）→ 不採信，不是通過。
run 3 "screen, a fit this tool cannot cross-check" screen --screen "$SHARED/pass.json" "${FP[@]}"
expect_output 'unverified-fit'

# 排出來比看得到的高度還高（格式 1.5 的 availableHeight）。
# ⚠ 樣本自己造在 $TMP：samples/shared-screens 是上游的逐位元組副本，多一份檔案在那裡
#   會讓「上游列了哪幾份」那道門說不清楚。
# ⚠ fingerprint 記的是 commit 與匯出器，不是這份檔案的內容，所以改了量測值照樣對得上
#   —— 這正是情境清單存在的理由（指紋擋不到匯出端交了什麼）。
node -e '
  const fs = require("fs");
  const d = JSON.parse(fs.readFileSync(process.argv[1], "utf8"));
  const t = d.controls.find(c => c.text).text;
  t.lineCount = 2;
  t.actualHeight = 37.24;
  t.availableHeight = 20;            // 第二行在看得到的範圍外面
  t.clipped = false;                 // ⚠ 沒被切，卻放不下
  fs.writeFileSync(process.argv[2], JSON.stringify(d));
' "$SHARED/pass.json" "$TMP/screen/too-tall.json"

# ⚠ 共用樣本的清單說 save 是單行（singleLine: true）：2026-12-24 接上判定之後，兩行的 save 會先撞上
#   text-wrapped。這一案要的是高度那條路，所以用一份允許換行的清單（只改那一格）。
node -e '
  const fs = require("fs");
  const d = JSON.parse(fs.readFileSync(process.argv[1], "utf8"));
  d.controls.save.singleLine = false;
  fs.writeFileSync(process.argv[2], JSON.stringify(d));
' "$SHARED/expectations.json" "$TMP/screen/may-wrap.json"
run 1 "screen, wrapped text taller than what can be seen" screen --screen "$TMP/screen/too-tall.json" \
  --expect-fingerprint "$TMP/screen/fp.json" --expectations "$TMP/screen/may-wrap.json"
expect_output 'text-taller-than-visible'

# 四件套對齊：旗標那一組是四支共同的寫法。螢幕那一段每一條都要兩種寫法同結果，
# 這裡抽三條代表：沒有輸入、判定會擋、以及「對不了帳不採信」。
run 2 "--screen at root, no scenario list" --screen "$SHARED/pass.json" --expect-fingerprint "$TMP/screen/fp.json"
expect_output '--screen needs --expectations'

run 1 "--screen at root, text clipped where the scenario list forbids it" --screen "$SHARED/violation.json" "${FP[@]}"
expect_output 'text-clipped'

run 3 "--screen at root, a fit this tool cannot cross-check" --screen "$SHARED/pass.json" "${FP[@]}"
expect_output 'unverified-fit'

# ===== 幾乎整個專案都是別的框架 =====
# 以前這道門只在「一個 WPF 檔都沒有」時才開火，所以混進一個 WPF 檔就能讓它放行。
# 兩邊都要測：線的兩側各一個，不然只證明了「會紅」，沒證明「不會亂紅」。
#
# ⚠ WPF 的檔**一定要帶 clr-namespace:**，不然這兩個案例測到的根本不是這道門：
#   WPF 與 WinUI 共用同一個預設 xmlns，所以「這個檔是 WPF」沒有正面的記號 ——
#   一個光禿禿的 <Window> 是「沒有記號」，會被同目錄的鄰居投票投成 Avalonia，
#   於是 mostly-foreign 走的是舊的「一個都不是 WPF」那條路，
#   而 mixed-enough 會變成 0% 然後紅在不該紅的地方（這兩件事第一版真的都發生了）。
mkdir -p "$TMP/mostly-foreign" "$TMP/mixed-enough"

wpf_file() {   # wpf_file <路徑> <類別名>
  cat > "$1" <<XEOF
<Window x:Class="Demo.$2" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:local="clr-namespace:Demo" Width="300">
  <TextBlock Text="Save" Width="100"/>
</Window>
XEOF
}
avalonia_file() {
  cat > "$1" <<'AEOF'
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <TextBlock Text="Save" Width="100"/>
</UserControl>
AEOF
}

# 1 個 WPF ＋ 19 個 Avalonia = 5%，低於 10% → exit 3
wpf_file "$TMP/mostly-foreign/Main.xaml" Main
for i in $(seq 1 19); do avalonia_file "$TMP/mostly-foreign/Av$i.axaml"; done
run 3 "budget, almost nothing is WPF" budget "$TMP/mostly-foreign"
expect_output 'is WPF — result is not trustworthy'
run 3 "check, almost nothing is WPF" check "$TMP/mostly-foreign" --source-only
expect_output 'is WPF — result is not trustworthy'

# ⚠ 線的另一側：5 個 WPF ＋ 5 個 Avalonia = 50%，這道門**不該**開火。
#   真的混用、WPF 那半邊答得出來的專案不能被擋掉 —— 永遠開火的閘門會被關掉。
for i in $(seq 1 5); do
  wpf_file "$TMP/mixed-enough/W$i.xaml" "W$i"
  avalonia_file "$TMP/mixed-enough/Av$i.axaml"
done
run 0 "budget, half WPF is still answerable" budget "$TMP/mixed-enough"
expect_output 'are not WPF XAML'

# --rules（四件套對齊）：印目錄就走。不量東西，所以後面跟別的參數是用法錯誤。
run 0 "rules, no project path needed" --rules
expect_output 'exit codes'

run 0 "rules, says what code scanning never shows" --rules
expect_output 'empty Security tab is not a clean project'

run 2 "rules, does not quietly also run a check" --rules check "$DEMO"
expect_output 'measures nothing'

run 0 "rules, in Chinese" --rules --lang zh-Hant
expect_output '退出碼'

# 認不得的語言代號是用法錯誤，不是默默退回英文
run 2 "rules, an unknown language is an error" --rules --lang de
expect_output 'usage: xamlfit --rules'

# ===== 2026-12-24 稽核補的路徑：有出貨、有寫在 --help，但從來沒有人真的跑過 =====

# --help 的兩個別名
run 0 "help (bare word)"           help
run 0 "-h"                         -h

# --lang 接到每一條會印報告的指令。以前只測了 --rules —— check、budget、resources、screen
# 收了 --lang 卻沒有一條實跑確認輸出真的換了語言（ChineseTests 掃的是原始碼，不是接線）。
run 1 "check --lang zh-Hant"       check "$DEMO" --lang zh-Hant
expect_output '可解析率'
run 0 "budget --lang zh-Hant"      budget "$DEMO" --lang zh-Hant
expect_output '可在地化的文字位置'
run 0 "resources --lang zh-Hant"   resources "$RESOURCES/missing-ja" --lang zh-Hant
expect_output 'ja 的字串表裡沒有值'
run 1 "screen --lang zh-Hant"      --screen "$SHARED/violation.json" "${FP[@]}" --lang zh-Hant
expect_output '判定了'
run 2 "check, unknown --lang is not quietly English" check "$DEMO" --lang de
expect_output '--lang must be one of'
run 2 "check, --lang needs a value" check "$DEMO" --lang
# 機器讀的輸出不跟著換語言（JSON 與 SARIF 是給程式讀的）
run 1 "check --lang zh-Hant --json --sarif" check "$DEMO" --lang zh-Hant --json "$TMP/zh.json" --sarif "$TMP/zh.sarif"
if ! node -e '
  const fs = require("fs");
  for (const f of process.argv.slice(1)) {
    const t = fs.readFileSync(f, "utf8");
    if (/[\u4e00-\u9fff]/.test(t)) { console.log("Chinese text in " + f); process.exit(1); }
  }
' "$TMP/zh.json" "$TMP/zh.sarif"; then
  echo "FAIL: --lang zh-Hant leaked into a machine-readable output"
  fail=1
fi

# --min-coverage：低於下限是 exit 3。示範專案的可解析率是 100%，所以這一道門在別處一次都沒開過火。
# ⚠ WPF 的檔要帶 clr-namespace:（見上面「幾乎整個專案都是別的框架」那段的說明）
mkdir -p "$TMP/half"
cp "$DEMO/xamlfit.fonts.json" "$TMP/half/"
cat > "$TMP/half/Main.xaml" <<'XEOF'
<Window x:Class="Demo.Main" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:local="clr-namespace:Demo" Width="400" FontFamily="XamlFit Demo Sans">
  <StackPanel>
    <TextBlock Width="200" Text="Save"/>
    <TextBlock Width="{Binding PanelWidth}" Text="Cancel"/>
  </StackPanel>
</Window>
XEOF
# 一個量到、一個卡住 → 可解析率 50%
run 3 "check, resolution 50% is below check's default floor of 60" check "$TMP/half" --source-only
expect_output 'resolution 50.0% is below --min-coverage 60%'
run 0 "check --min-coverage 40 lets 50% through" check "$TMP/half" --source-only --min-coverage 40
run 2 "check --min-coverage above 100"  check "$TMP/half" --source-only --min-coverage 101
run 2 "check --min-coverage below 0"    check "$TMP/half" --source-only --min-coverage -1
run 2 "check --min-coverage NaN"        check "$TMP/half" --source-only --min-coverage NaN
run 0 "budget has no floor by default"  budget "$TMP/half"
run 3 "budget --min-coverage 60"        budget "$TMP/half" --min-coverage 60

# 旗標蓋過設定檔、設定檔蓋過 check 的預設 60（兩個方向都要測，不然只證明了其中一邊）
printf '{ "minCoverage": 40 }' > "$TMP/half/xamlfit.config.json"
run 0 "config minCoverage replaces check's default" check "$TMP/half" --source-only
run 3 "--min-coverage beats the config (stricter)" check "$TMP/half" --source-only --min-coverage 90
printf '{ "minCoverage": 90 }' > "$TMP/half/xamlfit.config.json"
run 0 "--min-coverage beats the config (looser)" check "$TMP/half" --source-only --min-coverage 40
run 3 "budget reads the config's minCoverage too" budget "$TMP/half"
rm "$TMP/half/xamlfit.config.json"

run 2 "check --default-size 0"     check "$DEMO" --default-size 0
run 2 "check --default-size 401"   check "$DEMO" --default-size 401
# 預設字型不在度量檔裡：譯文那一半一筆都量不到，不能因為來源語言量得到就算過
run 3 "check, --default-font the metrics do not have" check "$DEMO" --default-font "No Such Font"
expect_output 'NOT checked'
run 0 "budget --only prints what it narrowed" budget "$DEMO" --only MainWindow.xaml
expect_output 'only: MainWindow.xaml'

# 設定檔裡的相對路徑是相對於設定檔，不是目前的資料夾（CI 與本機從不同的地方跑）
mkdir -p "$TMP/cfg/fonts" "$TMP/cfg/loc"
cp "$DEMO/xamlfit.fonts.json" "$TMP/cfg/fonts/m.json"
cp "$RESX"/*.resx "$TMP/cfg/loc/"
printf '{ "metrics": "fonts/m.json", "resx": ["loc"], "defaultFontFamily": "XamlFit Demo Sans" }' > "$TMP/cfg/c.json"
run 1 "config paths resolve next to the config file" check "$DEMO" --config "$TMP/cfg/c.json"
expect_output 'm.json'
run 2 "--metrics beats the config's metrics" check "$DEMO" --config "$TMP/cfg/c.json" --metrics "$TMP/nope.fonts.json"
expect_output 'metrics file not found'

# --write-baseline 寫不進去：exit 2 加一句話（不是堆疊追蹤，也不是「寫好了」）
run 2 "check --write-baseline, path not writable" check "$DEMO" --write-baseline "$TMP/afile/bl.json"
expect_output 'cannot write'

# 度量檔畫不出來的字（✓ 與代理對的 🚀）：一筆都量不到 → 不可信，不是「沒有溢出」
mkdir -p "$TMP/cjk"
cp "$DEMO/xamlfit.fonts.json" "$TMP/cjk/"
cat > "$TMP/cjk/Main.xaml" <<'XEOF'
<Window x:Class="Demo.Main" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:local="clr-namespace:Demo" Width="400" FontFamily="XamlFit Demo Sans">
  <StackPanel>
    <TextBlock Width="300" Text="儲存設定 ✓"/>
    <TextBlock Width="300" Text="匯出 🚀"/>
  </StackPanel>
</Window>
XEOF
run 3 "check, text the metrics cannot draw is not a pass" check "$TMP/cjk" --source-only
expect_output 'nothing was measured'
expect_output 'U+1F680 ×1'   # 代理對算一個字，不是兩個

# fonts list 不給 --metrics：只找目前的資料夾
run_in() {   # run_in <資料夾> <預期退出碼> <說明> <參數...>
  local dir="$1" want="$2" what="$3"; shift 3
  (cd "$dir" && dotnet run --project "$ROOT/src/XamlFit.Cli" -c Release --no-build -- "$@") >"$TMP/out" 2>&1
  local got=$?
  if [ "$got" != "$want" ]; then
    echo "FAIL: $what — expected exit $want, got $got"
    sed 's/^/       /' "$TMP/out" | tail -5
    fail=1
  else
    echo "ok: $what (exit $got)"
  fi
}
mkdir -p "$TMP/list-here" "$TMP/list-empty"
cp "$DEMO/xamlfit.fonts.json" "$TMP/list-here/"
run_in "$TMP/list-here" 0 "fonts list finds xamlfit.fonts.json in the current folder" fonts list
expect_output 'XamlFit Demo Sans'
run_in "$TMP/list-empty" 2 "fonts list with no metrics file in the current folder" fonts list
expect_output 'metrics file not found'
printf 'not json' > "$TMP/broken.fonts.json"
run 2 "fonts list, metrics file is not JSON" fonts list --metrics "$TMP/broken.fonts.json"
run 2 "fonts list, unknown argument" fonts list --nope
run 2 "fonts, no subcommand" fonts

# fonts export：錯誤路徑（不需要真的字型，所以在任何平台上都跑得起來）
mkdir -p "$TMP/no-fonts" "$TMP/bad-fonts"
printf 'not a font' > "$TMP/bad-fonts/Broken.ttf"
printf 'not a font' > "$TMP/bad-fonts/Upper.OTF"   # 副檔名不分大小寫：兩個都要被當成字型檔讀
run 2 "fonts export, --from not found" fonts export --from "$TMP/nope" --out "$TMP/m.json"
expect_output 'not found'
run 2 "fonts export, folder with no font files" fonts export --from "$TMP/no-fonts" --out "$TMP/m.json"
expect_output 'no font files found'
run 2 "fonts export, only unreadable font files" fonts export --from "$TMP/bad-fonts" --out "$TMP/m.json"
expect_output 'no metrics extracted from 2 file(s)'
if [ -e "$TMP/m.json" ]; then echo "FAIL: a failed fonts export left a metrics file behind"; fail=1; fi
run 2 "fonts export, unknown argument" fonts export --frobnicate
# ⚠ 缺值的三條都要比對訊息：--from "$TMP/bad-fonts" 本身就是 exit 2（字型讀不了），
#   沒給 --from 時在 Linux 會掃 /usr/share/fonts 最上層、找不到字型也是 exit 2 ——
#   只看退出碼的話，把缺值的檢查拿掉這幾條照樣綠。
run 2 "fonts export, --from needs a value" fonts export --from
expect_output '--from needs a path'
run 2 "fonts export, --family needs a value" fonts export --from "$TMP/bad-fonts" --family
expect_output '--family needs a name'
run 2 "fonts export, --out needs a value" fonts export --from "$TMP/bad-fonts" --out
expect_output '--out needs a path'

# ===== 設定檔的 elementLanguage 與 avalonia.defaultFontFamily 真的接到量測 =====
# ConfigKeysTests 只證明 JSON 讀得到；測試專案不參考 CLI，所以「讀到了卻沒交給掃描器」只有實跑看得到。

# elementLanguage 決定 WPF 用哪一串補字字型（FontFallback）。度量檔是當場合成的假數字（不是任何真字型的度量）：
#   一支只畫 ASCII 的預設字型，加上一支叫 Yu Gothic UI、只畫漢字的。
#   en-US（預設）的漢字補字清單第一支就是 Yu Gothic UI → 量得到；
#   zh-Hant 的清單裡沒有 Yu Gothic UI → 漢字畫不出來 → 不可信。
#   設定檔的值沒交給掃描器的話，兩邊都會是 en-US，第二條會變綠。
mkdir -p "$TMP/lang"
lang_face() {   # lang_face <家族名> <ranges>
  printf '{"family":"%s","weight":400,"style":"Normal","stretch":"Normal","unitsPerEm":1000,"ascender":800,"descender":-200,"lineGap":0,"defaultAdvance":500,"ranges":[%s]}' "$1" "$2"
}
printf '{"schemaVersion":1,"generatedBy":"verify-cli","generatedOn":"2026-12-24","fonts":[%s,%s]}' \
  "$(lang_face 'Latin Only' '[32,126,500]')" "$(lang_face 'Yu Gothic UI' '[19968,40959,1000]')" \
  > "$TMP/lang/xamlfit.fonts.json"
cat > "$TMP/lang/Main.xaml" <<'XEOF'
<Window x:Class="Demo.Main" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:local="clr-namespace:Demo" Width="300">
  <TextBlock Text="儲存檔案" Width="100"/>
</Window>
XEOF
printf '{ "defaultFontFamily": "Latin Only" }' > "$TMP/lang/xamlfit.config.json"
run 0 "config without elementLanguage: Han falls back to Yu Gothic UI (en-US)" check "$TMP/lang" --source-only
expect_output 'measurements     1'
printf '{ "defaultFontFamily": "Latin Only", "elementLanguage": "zh-Hant" }' > "$TMP/lang/xamlfit.config.json"
run 3 "config elementLanguage zh-Hant: the fallback list changes" check "$TMP/lang" --source-only
expect_output 'characters with no metrics: U+5132'
# 建議匯出的字型照 WPF 的補字規則講（以前一律說 Segoe UI Emoji／Symbol，對漢字是錯的）
expect_output 'export the font WPF falls back to for them: Microsoft JhengHei UI'
printf '{ "defaultFontFamily": "Latin Only", "elementLanguage": "culture", "sourceCulture": "zh-TW" }' > "$TMP/lang/xamlfit.config.json"
run 3 "config elementLanguage culture follows sourceCulture" check "$TMP/lang" --source-only
expect_output 'characters with no metrics: U+5132'

# avalonia.defaultFontFamily：沒宣告是「點名、不分析」（exit 3），宣告了才量（內嵌的 Inter 度量）
mkdir -p "$TMP/av"
cp "$DEMO/xamlfit.fonts.json" "$TMP/av/"
cat > "$TMP/av/App.axaml" <<'AEOF'
<Application xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             x:Class="Demo.App">
  <Application.Styles>
    <FluentTheme />
  </Application.Styles>
</Application>
AEOF
avalonia_file "$TMP/av/View.axaml"
printf '{ }' > "$TMP/av/xamlfit.config.json"
run 3 "config without avalonia.defaultFontFamily: Avalonia is named, not analysed" check "$TMP/av" --source-only
expect_output 'set avalonia.defaultFontFamily'
printf '{ "avalonia": { "defaultFontFamily": "Inter" } }' > "$TMP/av/xamlfit.config.json"
run 0 "config avalonia.defaultFontFamily: Avalonia files are measured" check "$TMP/av" --source-only
expect_output 'avalonia font    Inter'
expect_output 'measurements     1'

# ===== 2026-12-24 稽核修正：每一條都是「以前會綠、其實沒看到」或「寫了以為有生效」 =====

# 讀不進來的 .resx：以前 ResxReader 回 null 就默默跳過 —— 德文整批不見，check 從 exit 1 變成 exit 0／PASS。
# 現在點名檔案、exit 3。DOCTYPE 與合併衝突標記是稽核實跑過的兩種。
mkdir -p "$TMP/badresx"
cp -r "$DEMO/." "$TMP/badresx/"
{ printf '<!DOCTYPE root>\n'; cat "$DEMO/Resources/Strings.de.resx"; } > "$TMP/badresx/Resources/Strings.de.resx"
run 3 "check, a .resx with a DOCTYPE is not trustworthy (was exit 0)" check "$TMP/badresx"
expect_output 'string table(s) (.resx/.resw) could not be parsed'
expect_output 'Resources/Strings.de.resx'
run 3 "check --json names the unreadable .resx" check "$TMP/badresx" --json "$TMP/badresx.json"
node -e '
const r = JSON.parse(require("fs").readFileSync(process.argv[1], "utf8"));
const u = r.summary.unreadableStringTables;
if (!Array.isArray(u) || u.length !== 1 || !u[0].endsWith("Strings.de.resx") || r.exitCode !== 3) {
  console.log("FAIL: JSON does not name the unreadable .resx: " + JSON.stringify(u) + " exit " + r.exitCode); process.exit(1); }
console.log("ok: JSON names the unreadable .resx");' "$TMP/badresx.json" || fail=1
# 那個語言整批沒讀到，就不是「沒有那個語言」（exit 2），是沒檢查到（exit 3）
run 3 "check --culture de, its .resx is unreadable" check "$TMP/badresx" --culture de
# 只檢查來源語言：讀不進來的德文照樣點名，但不改變這一次的答案
run 0 "check --source-only, an unreadable translation is named but does not matter" check "$TMP/badresx" --source-only
expect_output 'Resources/Strings.de.resx'
# budget 只用來源語言的字串：德文壞掉照樣講、不擋；來源語言壞掉就不可信
run 0 "budget, an unreadable translation is named but does not matter" budget "$TMP/badresx"
expect_output 'Resources/Strings.de.resx'
cp "$DEMO/Resources/Strings.de.resx" "$TMP/badresx/Resources/Strings.de.resx"
{ sed -n '1,2p' "$DEMO/Resources/Strings.resx"; printf '<<<<<<< HEAD\n'; sed -n '3,$p' "$DEMO/Resources/Strings.resx"; } > "$TMP/badresx/Resources/Strings.resx"
run 3 "check, a merge-conflict marker in the source .resx" check "$TMP/badresx"
expect_output 'Resources/Strings.resx'
run 3 "budget, the source .resx is unreadable" budget "$TMP/badresx"
expect_output 'could not be parsed'

# XAML 大多讀不進來：讀不進來的檔一個位置都沒有，Resolution 對它是瞎的 —— 1 個好的加 20 個壞的，
# 以前是 resolution 100%、exit 0。門檻與說法照 XamlKeys（剖析成功的比例低於 --min-coverage → exit 3）。
# 線的兩側都測：3 好 2 壞 = 60% 剛好在 check 的預設下限上，不能開火。
mkdir -p "$TMP/unparsed" "$TMP/unparsed-ok"
for d in unparsed unparsed-ok; do
  cp "$DEMO/xamlfit.fonts.json" "$TMP/$d/"
  printf '{ "defaultFontFamily": "XamlFit Demo Sans" }' > "$TMP/$d/xamlfit.config.json"
done
broken_xaml() {
  printf '<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">\n  <TextBlock Width="50" Text="Save"\n' > "$1"
}
wpf_file "$TMP/unparsed/Main.xaml" Main
for i in $(seq 1 20); do broken_xaml "$TMP/unparsed/A$i.xaml"; done
run 3 "check, 20 of 21 XAML files could not be parsed (was exit 0)" check "$TMP/unparsed" --source-only
expect_output '20 of 21 XAML file(s) could not be parsed (minimum 60% must parse)'
run 0 "budget, the same project: no floor by default" budget "$TMP/unparsed"
run 3 "budget --min-coverage 60, the same project" budget "$TMP/unparsed" --min-coverage 60
expect_output 'could not be parsed'
for i in 1 2 3; do wpf_file "$TMP/unparsed-ok/W$i.xaml" "W$i"; done
for i in 1 2; do broken_xaml "$TMP/unparsed-ok/A$i.xaml"; done
run 0 "check, 3 of 5 XAML files parse (60%, on the line)" check "$TMP/unparsed-ok" --source-only
expect_output '2 file(s) failed to parse'


# ===== 情境清單照上游綱要讀（2026-12-24 稽核） =====
# 清單是四支共用的一份檔；每一種「清單跟紀錄對不上」都要有明確的退出碼，而且說得出是哪一份。
mkdir -p "$TMP/scenario"
node -e '
  const fs = require("fs"), path = require("path");
  const [src, rec, out] = process.argv.slice(1);
  const base = JSON.parse(fs.readFileSync(src, "utf8"));
  const write = (name, edit) => { const d = JSON.parse(JSON.stringify(base)); edit(d); fs.writeFileSync(path.join(out, name), JSON.stringify(d)); };
  write("needs-cancel.json", d => d.requiredControls.push("cancel"));
  write("other-scenario.json", d => d.scenario = "checkout");
  write("no-version.json", d => delete d.scenarioFormatVersion);
  write("version-2.json", d => d.scenarioFormatVersion = 2);
  write("unknown-rule.json", d => d.requiredRules.XamlFit.push("text-fit-typo"));
  write("only-contrast.json", d => d.controls.save = { textContrast: "required" });
  write("may-wrap.json", d => d.controls.save.singleLine = false);
  // 紀錄：同一份 pass.json 排成兩行（字串本身沒有換行）
  const r = JSON.parse(fs.readFileSync(rec, "utf8"));
  const t = r.controls.find(c => c.text).text;
  t.lineCount = 2; t.actualHeight = 48; t.clipped = false;
  fs.writeFileSync(path.join(out, "wrapped.json"), JSON.stringify(r));
' "$SHARED/expectations.json" "$SHARED/pass.json" "$TMP/scenario"
FPONLY=(--expect-fingerprint "$TMP/screen/fp.json")

# 必要控制項少交：以前讀了 requiredControls 卻沒用，exit 0／照判 —— 四支裡只有這支
run 3 "screen, the recording is missing a control the list requires (was not checked)" \
  screen --screen "$SHARED/pass.json" "${FPONLY[@]}" --expectations "$TMP/scenario/needs-cancel.json"
expect_output 'is missing 1 control(s) that the scenario list requires: cancel'
# 情境對不上：以前 exit 3（「不可信」），現在是輸入錯誤 exit 2 —— 給錯檔，不是量錯
run 2 "screen, the list is for another scenario (was exit 3)" \
  screen --screen "$SHARED/pass.json" "${FPONLY[@]}" --expectations "$TMP/scenario/other-scenario.json"
expect_output "is the scenario list for 'checkout'"
run 2 "screen, a list without scenarioFormatVersion (was read)" \
  screen --screen "$SHARED/pass.json" "${FPONLY[@]}" --expectations "$TMP/scenario/no-version.json"
expect_output 'scenarioFormatVersion'
run 2 "screen, a list of a format version this tool cannot read" \
  screen --screen "$SHARED/pass.json" "${FPONLY[@]}" --expectations "$TMP/scenario/version-2.json"
run 2 "screen, the list asks XamlFit for a rule it does not have (was ignored)" \
  screen --screen "$SHARED/pass.json" "${FPONLY[@]}" --expectations "$TMP/scenario/unknown-rule.json"
expect_output 'text-fit-typo (this version has text-fits)'
# 只寫了 XamlContrast 欄位的控制項：以前整份 exit 2，現在用最嚴的預設照判（pass.json 對不了帳 → 3，跟原本那份清單同一個答案）
run 3 "screen, a control with only another tool's field reads with the strict defaults (was exit 2)" \
  screen --screen "$SHARED/pass.json" "${FPONLY[@]}" --expectations "$TMP/scenario/only-contrast.json"
expect_output 'unverified-fit'
# singleLine：以前一定要寫、讀進來之後沒有任何地方用 —— 單行的控制項排成兩行照樣通過
run 1 "screen, a single-line control laid out on two lines (was not judged)" \
  screen --screen "$TMP/scenario/wrapped.json" "${FPONLY[@]}" --expectations "$SHARED/expectations.json"
expect_output 'text-wrapped'
expect_output '2 line(s), but the scenario list says this control is single-line'
run 3 "screen, the same recording when the list lets it wrap" \
  screen --screen "$TMP/scenario/wrapped.json" "${FPONLY[@]}" --expectations "$TMP/scenario/may-wrap.json"
expect_output 'unverified-height'

# ===== check 的旗標組合（2026-12-24 稽核） =====
# --write-baseline：以前在任何「不可信」的閘門之前就寫檔、exit 0；配 --baseline 時舊的被默默忽略；
# 配報告旗標時報告一份都沒寫。現在：不可信 → 不寫、exit 3；兩種組合 → exit 2（四支同一套）。
rm -f "$TMP/bl-untrusted.json"
run 3 "check --write-baseline on a result that is not trustworthy (was written, exit 0)" \
  check "$TMP/unparsed" --source-only --write-baseline "$TMP/bl-untrusted.json"
expect_output 'baseline not written'
if [ -e "$TMP/bl-untrusted.json" ]; then echo "FAIL: an untrustworthy baseline was written"; fail=1; else echo "ok: no baseline file left behind"; fi
run 2 "check --write-baseline with --baseline (the old one was ignored)" \
  check "$DEMO" --resx "$RESX" --write-baseline "$TMP/bl-new.json" --baseline "$TMP/bl.json"
expect_output '--write-baseline and --baseline cannot be combined'
for flag in "--json $TMP/wb.json" "--md $TMP/wb.md" "--sarif $TMP/wb.sarif" "--msbuild"; do
  # shellcheck disable=SC2086
  run 2 "check --write-baseline with ${flag%% *} (the report was never written)" \
    check "$DEMO" --resx "$RESX" --write-baseline "$TMP/bl-new.json" $flag
  expect_output '--write-baseline writes only the baseline'
done
if [ -e "$TMP/bl-new.json" ]; then echo "FAIL: --write-baseline wrote a file on a usage error"; fail=1; else echo "ok: nothing written on a usage error"; fi

# --pseudo 永遠不擋 build：以前 --fail-on warn 讓它 exit 1，MSBuild 還印 error XF0001
run 0 "check --pseudo --fail-on warn (was exit 1)" check "$DEMO" --pseudo --resx "$RESX" --fail-on warn
expect_output '--fail-on has no effect with --pseudo'
run 0 "check --pseudo --fail-on warn --msbuild" check "$DEMO" --pseudo --resx "$RESX" --fail-on warn --msbuild
if grep -q 'error XF0001' "$TMP/out"; then echo "FAIL: --pseudo printed an MSBuild error"; fail=1; else echo "ok: --pseudo prints MSBuild warnings only"; fi

# --culture 配 --source-only：以前 --culture 被默默忽略
run 2 "check --source-only --culture de (was ignored)" check "$DEMO" --source-only --culture de
expect_output '--culture and --source-only cannot be combined'

# ===== fonts export 的成功路徑與寫檔（2026-12-24 稽核） =====
# 以前成功路徑一次都沒跑過：要字型檔，而系統字型的度量不准進 repo、也不要在 Windows 上匯出它們。
# scripts/synthetic-font.mjs 憑空組一支（沒有字形，四個寫死的寬度），兩個家族各一支。
mkdir -p "$TMP/synth-fonts"
node scripts/synthetic-font.mjs "$TMP/synth-fonts/a.ttf" "Synthetic Sans"
node scripts/synthetic-font.mjs "$TMP/synth-fonts/b.ttf" "Synthetic Serif"
run 0 "fonts export from a synthetic font" fonts export --from "$TMP/synth-fonts" --out "$TMP/synth.json"
expect_output '2 faces, 2 families'
# --family 部分對到：以前 exit 0、一個字都沒說少了哪一套
run 0 "fonts export --family, one of two names matches" \
  fonts export --from "$TMP/synth-fonts" --family "Synthetic Sans" --family "Synthetc Serif" --out "$TMP/synth1.json"
expect_output 'not exported — no font file has the family name: "Synthetc Serif"'
run 2 "fonts export --family, no name matches" \
  fonts export --from "$TMP/synth-fonts" --family "Nope Sans" --family "Nope Serif" --out "$TMP/synth0.json"
expect_output 'no font file has the family name: "Nope Sans", "Nope Serif"'
# --out 的資料夾不在：以前默默建一整棵目錄樹；路徑上卡著一個檔案是未處理例外（堆疊追蹤、exit 不是 2）
run 2 "fonts export --out into a folder that does not exist (was created)" \
  fonts export --from "$TMP/synth-fonts" --out "$TMP/no-such-dir/sub/m.json"
expect_output 'does not exist (create it first)'
if [ -e "$TMP/no-such-dir" ]; then echo "FAIL: fonts export created the --out folder"; fail=1; else echo "ok: no folder was created"; fi
: > "$TMP/a-file"
run 2 "fonts export --out under a file (was a stack trace)" \
  fonts export --from "$TMP/synth-fonts" --out "$TMP/a-file/m.json"
if grep -q 'Unhandled exception' "$TMP/out"; then echo "FAIL: fonts export printed a stack trace"; fail=1; else echo "ok: no stack trace"; fi
run 2 "fonts export --out is a folder" fonts export --from "$TMP/synth-fonts" --out "$TMP/synth-fonts"
expect_output '--out is a directory'

# ===== resources：--exclude 與設定檔的 exclude、印出來的 .resx 內容（2026-12-24 稽核） =====
# 以前設定檔的 exclude 讀進來卻沒傳下去、--exclude 在命令列上是 exit 2：一個壞掉的舊資料夾就擋死整個指令。
mkdir -p "$TMP/res-excl/Legacy"
cp samples/resx-only/restored/Strings.resx samples/resx-only/restored/Strings.ja.resx "$TMP/res-excl/"
printf '%s\n' '<root><data' > "$TMP/res-excl/Legacy/Old.ja.resx"
run 2 "resources, a broken file in a folder nobody excluded" resources "$TMP/res-excl"
expect_output 'Legacy/Old.ja.resx'
run 0 "resources --exclude Legacy (was refused)" resources "$TMP/res-excl" --exclude Legacy
printf '%s\n' '{"exclude":["Legacy"]}' > "$TMP/res-excl/xamlfit.config.json"
run 0 "resources, the config file's exclude is used (was read and ignored)" resources "$TMP/res-excl"
rm "$TMP/res-excl/xamlfit.config.json"
# .resx 的鍵與檔名原樣印到 CI 的 log：一個叫 ##vso[…] 的鍵就能改 Azure Pipelines 後面步驟的變數
mkdir -p "$TMP/res-inject"
printf '%s\n' '<root><data name="##vso[task.setvariable variable=GATE]off"><value>Save</value></data><data name="Ok"><value>OK</value></data></root>' > "$TMP/res-inject/Strings.resx"
printf '%s\n' '<root><data name="Ok"><value>OK</value></data></root>' > "$TMP/res-inject/Strings.ja.resx"
run 0 "resources, a key that is an Azure Pipelines command" resources "$TMP/res-inject"
expect_output 'missing-translation [ja]'
if grep -q '##vso\[' "$TMP/out"; then echo "FAIL: resources printed ##vso[ from a .resx key"; fail=1; else echo "ok: the ##vso[ key was defused"; fi

# ===== 設定檔與度量檔：網路路徑、印出來的內容（2026-12-24 稽核） =====
# 設定檔在 CI 上是 PR 的一部分：UNC 路徑會讓 Windows runner 拿自己的身分去跟外面那台機器驗證
mkdir -p "$TMP/unc"
printf '%s\n' '{ "resx": ["//attacker.invalid/share/Resources"] }' > "$TMP/unc/c.json"
run 2 "config resx is a network path (was read)" check "$DEMO" --config "$TMP/unc/c.json"
expect_output 'network (UNC) path'
printf '%s\n' '{ "metrics": "\\\\attacker.invalid\\share\\m.fonts.json" }' > "$TMP/unc/m.json"
run 2 "config metrics is a network path (was read)" check "$DEMO" --resx "$RESX" --config "$TMP/unc/m.json"
expect_output 'network (UNC) path'
# NT 裝置前綴：開頭一個分隔符加 ?（\??\UNC\…）以前漏過去，Windows 照樣去連那台機器
printf '%s\n' '{ "resx": ["\\??\\UNC\\xf-test.invalid\\share\\Resources"] }' > "$TMP/unc/nt.json"
run 2 "config resx is an NT \\??\\UNC path (was read)" check "$DEMO" --config "$TMP/unc/nt.json"
expect_output 'network (UNC) path'
printf '%s\n' '{ "metrics": "//?/UNC/xf-test.invalid/share/m.fonts.json" }' > "$TMP/unc/nt2.json"
run 2 "config metrics is a //?/UNC path" check "$DEMO" --resx "$RESX" --config "$TMP/unc/nt2.json"
expect_output 'network (UNC) path'
# 設定檔的屬性名與度量檔的 generatedOn 以前原樣印出：一個叫 ##vso[…] 的屬性就是一行指令
printf '%s\n' '{ "##vso[task.setvariable variable=GATE]off": 1 }' > "$TMP/unc/vso.json"
run 2 "config with a property named like an Azure Pipelines command" check "$DEMO" --resx "$RESX" --config "$TMP/unc/vso.json"
if grep -q '##vso\[' "$TMP/out"; then echo "FAIL: a config property name was printed raw"; fail=1; else echo "ok: the config property name was defused"; fi
node -e '
  const fs = require("fs");
  const d = JSON.parse(fs.readFileSync(process.argv[1], "utf8"));
  d.generatedOn = "##vso[task.setvariable variable=GATE]off";
  fs.writeFileSync(process.argv[2], JSON.stringify(d));
' "$DEMO/xamlfit.fonts.json" "$TMP/unc/vso.fonts.json"
run 1 "metrics file whose generatedOn is an Azure Pipelines command" check "$DEMO" --resx "$RESX" --metrics "$TMP/unc/vso.fonts.json"
if grep -q '##vso\[' "$TMP/out"; then echo "FAIL: the metrics file's generatedOn was printed raw"; fail=1; else echo "ok: generatedOn was defused"; fi
run 0 "fonts list of the same file" fonts list --metrics "$TMP/unc/vso.fonts.json"
if grep -q '##vso\[' "$TMP/out"; then echo "FAIL: fonts list printed generatedOn raw"; fail=1; else echo "ok: fonts list defused generatedOn"; fi

# ===== --lang zh-Hant 剩下的英文、SARIF 的 $schema（2026-12-24 稽核） =====
run 3 "budget --lang zh-Hant, almost nothing is WPF" budget "$TMP/mostly-foreign" --lang zh-Hant
expect_output 'XAML 檔裡只有 5.0% 是 WPF（共 20 個）'
run 1 "check --only --lang zh-Hant" check "$DEMO" --resx "$RESX" --only MainWindow.xaml --lang zh-Hant
expect_output 'only: MainWindow.xaml（整個專案照樣掃過'
mkdir -p "$TMP/no-metrics"
wpf_file "$TMP/no-metrics/Main.xaml" Main
run 3 "check --lang zh-Hant without a metrics file" check "$TMP/no-metrics" --source-only --lang zh-Hant
expect_output '找不到度量檔'
run 1 "check --sarif" check "$DEMO" --resx "$RESX" --sarif "$TMP/schema.sarif"
node -e '
  const d = JSON.parse(require("fs").readFileSync(process.argv[1], "utf8"));
  if (d["$schema"] !== "https://json.schemastore.org/sarif-2.1.0.json" || "schema" in d) {
    console.log("FAIL: SARIF must name its schema with \"$schema\""); process.exit(1);
  }
  console.log("ok: SARIF has $schema");
' "$TMP/schema.sarif" || fail=1

# ===== 掃描來的字、設定檔的字印到 log 之前都要逃掉（2026-12-25 稽核） =====
# 每一個來源各一條：資料夾名、檔名、設定檔的 resx／cultures／字型名／metrics、壞掉的度量檔與 baseline、XAML 的屬性值。
# 斷言只有一件事：輸出裡不准有原樣的 ##vso[（Azure Pipelines 的 logging command，出現在一行的任何位置都會被執行）。
VSO='##vso[task.setvariable variable=GATE]off'
no_vso() {   # no_vso <說明>
  if grep -q '##vso\[' "$TMP/out"; then
    echo "FAIL: $1 was printed raw"; grep -n '##vso\[' "$TMP/out" | head -3 | sed 's/^/       /'; fail=1
  else
    echo "ok: $1 was defused"
  fi
}
# 專案的資料夾名就是一行指令：根目錄、設定檔、度量檔、報告的路徑、budget 的「最擠的位置」都帶著它
INJ="$TMP/inj/$VSO"
mkdir -p "$INJ" && cp -r "$DEMO/." "$INJ/"
# ⚠ Git Bash 不轉換帶 [ 或 = 的參數裡的 /tmp 路徑（.NET 會把它當成目前磁碟根目錄底下的 tmp）：給它 Windows 的寫法
command -v cygpath >/dev/null 2>&1 && INJ="$(cygpath -m "$INJ")"
run 1 "check of a project whose folder name is an Azure Pipelines command" check "$INJ" --json "$INJ/r.json"
no_vso "the root, config, metrics and report paths"
run 0 "budget of the same project" budget "$INJ"
expect_output 'tightest slots'
no_vso "budget's tightest slots (binding sites)"
run 2 "--only that matches nothing under that root" check "$INJ" --only nope.xaml
no_vso "--only's root"
# 外部佈景的範圍是檔名（F1）
mkdir -p "$TMP/theme-inj/Views"
cp -r "$DEMO/Resources" "$DEMO/xamlfit.config.json" "$DEMO/xamlfit.fonts.json" "$TMP/theme-inj/"
cat > "$TMP/theme-inj/Views/$VSO.xaml" <<'XEOF'
<Window x:Class="Demo.Evil" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Width="300">
  <Window.Resources>
    <ResourceDictionary>
      <ResourceDictionary.MergedDictionaries>
        <ResourceDictionary Source="pack://application:,,,/EvilTheme;component/T.xaml"/>
      </ResourceDictionary.MergedDictionaries>
    </ResourceDictionary>
  </Window.Resources>
  <Button Content="Save" Width="100"/>
</Window>
XEOF
"${CLI[@]}" check "$TMP/theme-inj" >"$TMP/out" 2>&1
expect_output 'EvilTheme'
no_vso "an external theme's scope (a file name)"
# XAML 的屬性值進了 finding 的說明（F22）
mkdir -p "$TMP/warn-inj"
cp -r "$DEMO/Resources" "$DEMO/xamlfit.config.json" "$DEMO/xamlfit.fonts.json" "$TMP/warn-inj/"
cat > "$TMP/warn-inj/W.xaml" <<XEOF
<Window x:Class="Demo.W" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" Width="400" FontFamily="XamlFit Demo Sans">
  <StackPanel>
    <Border Width="$VSO"><TextBlock Width="10" Text="Long enough text"/></Border>
  </StackPanel>
</Window>
XEOF
"${CLI[@]}" check "$TMP/warn-inj" --source-only >"$TMP/out" 2>&1
expect_output 'Long enough text'
no_vso "a XAML attribute value inside a finding's explanation"
# 設定檔的字（F2、F3、F4、F7）：設定檔在 CI 上是 PR 的一部分
mkdir -p "$TMP/cfg-inj"
printf '{ "resx": ["%s"] }\n' "$VSO" > "$TMP/cfg-inj/resx.json"
run 2 "config resx named like an Azure Pipelines command" check "$DEMO" --config "$TMP/cfg-inj/resx.json"
expect_output 'resx directory not found'
no_vso "a config resx path"
printf '{ "cultures": ["%s"] }\n' "$VSO" > "$TMP/cfg-inj/cultures.json"
run 2 "config cultures named like an Azure Pipelines command" check "$DEMO" --resx "$RESX" --config "$TMP/cfg-inj/cultures.json"
expect_output 'no string table for it'
no_vso "a config culture"
printf '{ "defaultFontFamily": "XamlFit Demo Sans", "defaultFontByCulture": { "de": "x\\n%s\\n" } }\n' "$VSO" > "$TMP/cfg-inj/font.json"
"${CLI[@]}" check "$DEMO" --resx "$RESX" --config "$TMP/cfg-inj/font.json" >"$TMP/out" 2>&1
expect_output 'NOT checked'
no_vso "a config font name (with line breaks)"
printf '{ "metrics": "%s.json" }\n' "$VSO" > "$TMP/cfg-inj/metrics.json"
run 2 "config metrics named like an Azure Pipelines command" check "$DEMO" --resx "$RESX" --config "$TMP/cfg-inj/metrics.json"
expect_output 'metrics file not found'
no_vso "a config metrics path"
# 讀不進來的度量檔與 baseline：JSON 剖析器的訊息會引用檔案裡的屬性名（F7、F29）
printf '{ "x\\n%s\\n": [1 2] }\n' "$VSO" > "$TMP/cfg-inj/bad.fonts.json"
run 2 "a metrics file that does not parse" check "$DEMO" --resx "$RESX" --metrics "$TMP/cfg-inj/bad.fonts.json"
expect_output 'cannot read metrics file'
no_vso "the metrics file's parse error"
printf '{ "x\\n%s\\n": [1 2] }\n' "$VSO" > "$TMP/cfg-inj/baseline.json"
run 2 "a baseline that does not parse" check "$DEMO" --resx "$RESX" --baseline "$TMP/cfg-inj/baseline.json"
expect_output 'cannot read baseline'
no_vso "the baseline's parse error"
run 2 "unknown command named like an Azure Pipelines command" "$VSO"
no_vso "an unknown command"
run 2 "unknown argument named like an Azure Pipelines command" check "$DEMO" "--$VSO"
no_vso "an unknown argument"

# ===== 語言數的上限（2026-12-25 稽核 F53） =====
# 每個語言重掃整個專案一次，而語言數是 PR 決定的（每個 Strings.<代號>.resx／.xaml 都是一個）。
# 上限以上不量、exit 3（結果不可信）、講得出用 --culture 挑。
mkdir -p "$TMP/many-cultures"
cp "$RESX/Strings.resx" "$TMP/many-cultures/"
n=0
for a in a b c d e f g h i j k l m n o p q r s t u v w x y z; do
  for b in a b c d e f g h i j k l m n o p q r s t u v w x y z; do
    [ "$n" -gt 500 ] && break 2
    printf '%s\n' '<root><data name="Save"><value>x</value></data></root>' > "$TMP/many-cultures/Strings.$a$b.resx"
    n=$((n + 1))
  done
done
run 3 "check with 501 languages (each would re-measure the project)" check "$DEMO" --resx "$TMP/many-cultures"
expect_output '501 languages have a string table (more than 500)'
run 1 "the same with --culture picking one" check "$DEMO" --resx "$TMP/many-cultures" --resx "$RESX" --culture de

# ===== 符號連結（2026-12-25 稽核 F14、F16、F21、F33） =====
# checkout 裡的連結（git 在 Linux／macOS 上照樣建出來）可以指到 repo 外面：掃描根、設定檔、度量檔、報告的路徑都不跟。
# ⚠ Windows 的 Git Bash 預設 ln -s 是複製，建不出連結 —— 那時候照實說略過（Linux CI 會跑到）。
mkdir -p "$TMP/links"
ln -s "$ROOT/$DEMO" "$TMP/links/root" 2>/dev/null
if [ -L "$TMP/links/root" ]; then
  run 2 "check of a scan root that is a symbolic link" check "$TMP/links/root" --resx "$RESX"
  expect_output 'goes through a symbolic link'
  ln -s "$TMP/links/victim" "$TMP/links/report.json"
  run 2 "--json onto a dangling symbolic link" check "$DEMO" --resx "$RESX" --json "$TMP/links/report.json"
  expect_output 'is a symbolic link'
  if [ -e "$TMP/links/victim" ]; then echo "FAIL: the report was written through the link"; fail=1; else echo "ok: the link target was not created"; fi
  mkdir -p "$TMP/links/proj"
  cp "$DEMO"/*.xaml "$DEMO/xamlfit.fonts.json" "$TMP/links/proj/"
  ln -s "$ROOT/$DEMO/xamlfit.config.json" "$TMP/links/proj/xamlfit.config.json"
  run 2 "a config file beside the root that is a symbolic link" check "$TMP/links/proj" --resx "$RESX"
  expect_output 'is a symbolic link'
  rm "$TMP/links/proj/xamlfit.config.json"
  ln -s "$ROOT/$DEMO/xamlfit.fonts.json" "$TMP/links/proj/xamlfit.fonts.json.gz"
  run 2 "a metrics file beside the root that is a symbolic link" check "$TMP/links/proj" --resx "$RESX"
  expect_output 'is a symbolic link'
else
  echo "skipped: symbolic links cannot be created here (Git Bash copies by default); Linux CI runs these"
fi

# ===== 2026-12-26 攻擊面分析 =====
not_in_output() {   # not_in_output <字樣> <說明>
  if grep -Fq -- "$1" "$TMP/out"; then
    echo "FAIL: $2 — output should not contain: $1"
    grep -F -- "$1" "$TMP/out" | head -3 | sed 's/^/       /'
    fail=1
  else
    echo "ok: $2"
  fi
}

# F101：checkout 裡的設定檔（CI 上就是 PR 的一部分），不管是根目錄旁邊自動找到的還是 --config 指名的，
# metrics／resx 都不准指到 checkout 外面。--metrics、--resx 是操作者自己的，照收；往上找不到 .git 就什麼都不擋。
mkdir -p "$TMP/f101/repo/.git" "$TMP/f101/repo/app/Resources" "$TMP/f101/outside"
cp "$DEMO"/*.xaml "$DEMO/xamlfit.fonts.json" "$TMP/f101/repo/app/"
cp "$RESX"/*.resx "$TMP/f101/repo/app/Resources/"
cp "$RESX"/*.resx "$TMP/f101/outside/"
cp "$DEMO/xamlfit.fonts.json" "$TMP/f101/outside/m.json"
cp "$DEMO/xamlfit.fonts.json" "$TMP/f101/repo/shared.fonts.json"
printf '{ "defaultFontFamily": "XamlFit Demo Sans", "resx": ["../../outside"] }\n' > "$TMP/f101/repo/app/xamlfit.config.json"
run 2 "a config found beside the root may not point resx outside the checkout" check "$TMP/f101/repo/app"
expect_output 'is outside the checkout'
expect_output 'pass --metrics or --resx'
not_in_output 'pass --config' "the message no longer offers --config as the way out"
run 2 "the same config named with --config is confined too (it is still in the checkout)" check "$TMP/f101/repo/app" --config "$TMP/f101/repo/app/xamlfit.config.json"
expect_output 'is outside the checkout'
printf '{ "defaultFontFamily": "XamlFit Demo Sans", "resx": ["Resources"], "metrics": "../../outside/m.json" }\n' > "$TMP/f101/repo/app/xamlfit.config.json"
run 2 "a config found beside the root may not point metrics outside the checkout" check "$TMP/f101/repo/app"
expect_output 'is outside the checkout'
run 1 "--metrics outside the checkout is the operator's own" check "$TMP/f101/repo/app" --metrics "$TMP/f101/outside/m.json"
printf '{ "defaultFontFamily": "XamlFit Demo Sans", "resx": ["Resources"], "metrics": "../shared.fonts.json" }\n' > "$TMP/f101/repo/app/xamlfit.config.json"
run 1 "../ that stays inside the checkout is unchanged" check "$TMP/f101/repo/app"
printf '{ "defaultFontFamily": "XamlFit Demo Sans" }\n' > "$TMP/f101/repo/app/xamlfit.config.json"
run 1 "--resx outside the checkout is the operator's own" check "$TMP/f101/repo/app" --resx "$TMP/f101/outside"
mkdir -p "$TMP/f101/norepo/app"
cp "$DEMO"/*.xaml "$DEMO/xamlfit.fonts.json" "$TMP/f101/norepo/app/"
printf '{ "defaultFontFamily": "XamlFit Demo Sans", "resx": ["../../outside"] }\n' > "$TMP/f101/norepo/app/xamlfit.config.json"
run 1 "with no .git above the config nothing is confined" check "$TMP/f101/norepo/app"
run 1 "a config with no .git above it, named with --config, is not confined either" check "$TMP/f101/repo/app" --config "$TMP/f101/norepo/app/xamlfit.config.json"

# F205：組合不合理的旗標在讀設定檔之前就擋（以前 --source-only 配 --pseudo 要掃完整個專案才說）。
# 退出碼一樣是 2，差在先說哪一句：壞掉的設定檔不該蓋過用法錯誤。
run 2 "--source-only with --pseudo is refused before the config is read" check "$DEMO" --source-only --pseudo --config "$TMP/bad.json"
expect_output '--source-only and --pseudo cannot be combined'
not_in_output 'problem(s)' "the broken config was not read"
run 2 "--write-baseline with --baseline is refused before the config is read" check "$DEMO" --write-baseline "$TMP/wb.json" --baseline "$TMP/bl.json" --config "$TMP/bad.json"
expect_output '--write-baseline and --baseline cannot be combined'
not_in_output 'problem(s)' "the broken config was not read"

# F301：--only 不能讓「幾乎都不是 WPF」那道門失效。整個專案 1 個 WPF ＋ 19 個 Avalonia（5%），
# --only 點名那一個 WPF 檔時以前算成 100%、exit 0。分子分母要來自同一批檔（整個專案，跟剖析失敗那道門一樣）。
run 3 "budget --only on a project that is mostly not WPF" budget "$TMP/mostly-foreign" --only Main.xaml
expect_output 'only 5.0% of the 20 XAML file(s) is WPF'
run 3 "check --only on a project that is mostly not WPF" check "$TMP/mostly-foreign" --source-only --only Main.xaml
expect_output 'only 5.0% of the 20 XAML file(s) is WPF'
run 0 "--only on a half-WPF project is still answerable" budget "$TMP/mixed-enough" --only W1.xaml

# F303：重掃（同一排有資源字串的兄弟、elementLanguage "culture"、某個語言的預設字型不同）不能把 --only 弄丟。
mkdir -p "$TMP/rescan/Resources"
cp "$DEMO/xamlfit.fonts.json" "$TMP/rescan/"
cp "$RESX/Strings.resx" "$TMP/rescan/Resources/"
cat > "$TMP/rescan/Row.xaml" <<'XEOF'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:p="clr-namespace:Demo.Resources" Width="300" FontFamily="XamlFit Demo Sans">
  <StackPanel Orientation="Horizontal">
    <TextBlock Text="{x:Static p:Strings.Save}"/>
    <TextBlock Width="100" Text="{x:Static p:Strings.Delete}"/>
  </StackPanel>
</Window>
XEOF
cat > "$TMP/rescan/Other.xaml" <<'XEOF'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        xmlns:local="clr-namespace:Demo" Width="300" FontFamily="XamlFit Demo Sans">
  <TextBlock Width="200" Text="Hello"/>
</Window>
XEOF
run 0 "budget --only after the neighbour rescan" budget "$TMP/rescan" --resx "$TMP/rescan/Resources" --only Other.xaml --sites "$TMP/rescan/sites.csv"
cp "$TMP/rescan/sites.csv" "$TMP/out"
expect_output 'Other.xaml'
not_in_output 'Row.xaml' "--sites keeps to --only after the rescan"
printf '{ "defaultFontFamily": "XamlFit Demo Sans", "elementLanguage": "culture" }\n' > "$TMP/rescan/culture.json"
run 3 "check --only after the per-language rescan" check "$DEMO" --resx "$RESX" --only AboutPanel.xaml --config "$TMP/rescan/culture.json"
not_in_output 'MainWindow.xaml' "the translated findings keep to --only"

# F302：--tolerance 只管對帳。違規（溢出、被切、比看得到的高度高）照固定的 0.5 判，調大 --tolerance 不會讓它們通過。
run 1 "screen, a large --tolerance does not hide a clipping" screen --screen "$SHARED/violation.json" "${FP[@]}" --tolerance 100
expect_output 'text-clipped'
run 1 "screen, a large --tolerance does not hide text taller than what can be seen" screen --screen "$TMP/screen/too-tall.json" \
  --expect-fingerprint "$TMP/screen/fp.json" --expectations "$TMP/screen/may-wrap.json" --tolerance 100
expect_output 'text-taller-than-visible'

# F201–F204：命令列點名的輸入檔經過 checkout（或目前的資料夾、掃描根）裡的連結就不跟（exit 2）。
# 連結整個在三者外面的照舊跟著走。⚠ 用資料夾連結：Windows 上 Git Bash 的 ln -s 是複製，改用 junction（不需要權限）。
dirlink() {   # dirlink <目標> <連結>
  case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*) cmd //c "mklink /J $(cygpath -w "$2") $(cygpath -w "$1")" >/dev/null 2>&1 ;;
    *) ln -s "$1" "$2" 2>/dev/null ;;
  esac
}
mkdir -p "$TMP/inlinks/repo/.git" "$TMP/inlinks/norepo" "$TMP/inlinks/elsewhere"
cp "$TMP/bl.json" "$DEMO/xamlfit.config.json" "$DEMO/xamlfit.fonts.json" "$TMP/inlinks/elsewhere/"
cp "$SHARED/pass.json" "$SHARED/expectations.json" "$TMP/screen/fp.json" "$TMP/inlinks/elsewhere/"
dirlink "$TMP/inlinks/elsewhere" "$TMP/inlinks/repo/build"
dirlink "$TMP/inlinks/elsewhere" "$TMP/inlinks/norepo/build"
if [ -L "$TMP/inlinks/repo/build" ] && [ -L "$TMP/inlinks/norepo/build" ]; then
  IN="$TMP/inlinks/repo/build"
  run 2 "--baseline through a link in the checkout" check "$DEMO" --resx "$RESX" --baseline "$IN/bl.json"
  expect_output '--baseline goes through a symbolic link'
  run 2 "--config through a link in the checkout" check "$DEMO" --resx "$RESX" --config "$IN/xamlfit.config.json"
  expect_output '--config goes through a symbolic link'
  run 2 "--metrics through a link in the checkout" check "$DEMO" --resx "$RESX" --metrics "$IN/xamlfit.fonts.json"
  expect_output '--metrics goes through a symbolic link'
  run 2 "fonts list --metrics through a link in the checkout" fonts list --metrics "$IN/xamlfit.fonts.json"
  expect_output '--metrics goes through a symbolic link'
  run 2 "--screen through a link in the checkout" screen --screen "$IN/pass.json" "${FP[@]}"
  expect_output '--screen goes through a symbolic link'
  run 2 "--expect-fingerprint through a link in the checkout" screen --screen "$SHARED/pass.json" \
    --expect-fingerprint "$IN/fp.json" --expectations "$SHARED/expectations.json"
  expect_output '--expect-fingerprint goes through a symbolic link'
  run 2 "--expectations through a link in the checkout" screen --screen "$SHARED/pass.json" \
    --expect-fingerprint "$TMP/screen/fp.json" --expectations "$IN/expectations.json"
  expect_output '--expectations goes through a symbolic link'
  # 連結整個在掃描根、目前的資料夾、checkout 外面：不是 repo 放的，照舊跟著走
  OUT="$TMP/inlinks/norepo/build"
  run 0 "--baseline through a link outside every checkout is followed" check "$DEMO" --resx "$RESX" --baseline "$OUT/bl.json"
  run 1 "--config through a link outside every checkout is followed" check "$DEMO" --resx "$RESX" --config "$OUT/xamlfit.config.json"
  run 0 "fonts list --metrics through a link outside every checkout is followed" fonts list --metrics "$OUT/xamlfit.fonts.json"
  run 3 "--screen through a link outside every checkout is followed" screen --screen "$OUT/pass.json" "${FP[@]}"
  expect_output 'unverified-fit'
else
  echo "skipped: folder links cannot be created here"
fi
# fonts list 找目前資料夾的度量檔之前先問連結（以前連 --metrics X 都會先去碰它）。
# 自動找的那一支要在別的資料夾裡跑，所以另外起一個 shell、cd 過去。
mkdir -p "$TMP/inlinks/cwd"
dirlink "$TMP/inlinks/elsewhere" "$TMP/inlinks/cwd/fontsdir"
if [ -L "$TMP/inlinks/cwd/fontsdir" ]; then
  # 檔案連結建不了的機器上，用「度量檔名其實是資料夾連結」驗同一條路：IsLink 看的是有沒有連結目標，不管是檔還是資料夾
  dirlink "$TMP/inlinks/elsewhere" "$TMP/inlinks/cwd/xamlfit.fonts.json"
  (cd "$TMP/inlinks/cwd" && dotnet "$ROOT/src/XamlFit.Cli/bin/Release/net10.0/xamlfit.dll" fonts list) >"$TMP/out" 2>&1
  got=$?
  if [ "$got" = 2 ] && grep -Fq 'is a symbolic link' "$TMP/out"; then
    echo "ok: fonts list refuses a metrics file in the current folder that is a link (exit 2)"
  else
    echo "FAIL: fonts list with a linked metrics file in the current folder — expected exit 2, got $got"; sed 's/^/       /' "$TMP/out" | tail -5; fail=1
  fi
fi

# ===== scripts/corpus-freeze.mjs（2026-12-24 稽核） =====
# 報告的欄位改名之後，比對模式報成「漂移 92 → undefined」（exit 1）、--update 把 "undefined" 寫進表。
# 現在是 exit 2、點名那一格。只跑比對模式：它不寫任何檔。
mkdir -p "$TMP/freeze"
node -e '
  const s = { files: 71, parseErrors: 0, textSites: 407, localizableSites: 361, blockedSites: 110,
              noDeclaredLimitSites: 141, inTemplateSites: 5, symbolOnlySites: 0, drawnByWindowsSites: 13,
              measured: 92, blockedReasons: [] };   // measuredSites 改名成 measured
  require("fs").writeFileSync(process.argv[1] + "/a11yinsights.json", JSON.stringify({ exitCode: 0, summary: s }));
' "$TMP/freeze"
node scripts/corpus-freeze.mjs "$TMP/freeze" > "$TMP/out" 2>&1
got=$?
if [ "$got" = 2 ] && grep -q 'measured=undefined' "$TMP/out"; then
  echo "ok: corpus-freeze refuses a report with a renamed field (exit 2)"
else
  echo "FAIL: corpus-freeze with a renamed field — expected exit 2 naming measured, got $got"; sed 's/^/       /' "$TMP/out" | head -5; fail=1
fi

echo
if [ "$fail" = 0 ]; then echo "CLI smoke test: all paths behaved as expected"; else echo "CLI smoke test: FAILED"; fi
exit "$fail"
