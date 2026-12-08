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

echo
if [ "$fail" = 0 ]; then echo "CLI smoke test: all paths behaved as expected"; else echo "CLI smoke test: FAILED"; fi
exit "$fail"
