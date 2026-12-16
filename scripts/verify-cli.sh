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
run 2 "--exclude is not a resources option" resources --resx "$RESX" --exclude Legacy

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

run 1 "screen, wrapped text taller than what can be seen" screen --screen "$TMP/screen/too-tall.json" "${FP[@]}"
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

echo
if [ "$fail" = 0 ]; then echo "CLI smoke test: all paths behaved as expected"; else echo "CLI smoke test: FAILED"; fi
exit "$fail"
