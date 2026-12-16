#!/usr/bin/env bash
# 語料重跑：corpus-fetch.sh 抓下來的公開專案（commit 釘在 docs/corpus.tsv）。
#
#   scripts/corpus-run.sh <輸出目錄> [名稱…]
#
# 每個專案一份 JSON（給 corpus-freeze.mjs 讀）與一份文字輸出（給人讀）。
#
# ⚠ **度量檔是合成的**（samples/corpus/xamlfit.fonts.json，prototype/DemoMetrics --corpus 產的）。
#   寬度是示範字型的，只是掛在語料實際寫的家族名下面，好讓量測那條路真的被走到 ——
#   **那些像素不是那些專案真的會顯示的寬度**。它守的是「分析有沒有變」，不是「數字對不對」。
#   跟真字型綁在一起的那一層（字距表、阿拉伯文與印度系文字的叢集、合成粗體的 0.02 em、
#   Display 模式的 hdmx）**這裡守不到**，那一層靠單元測試與 prototype/WpfOracle。
#   ⚠ 為什麼不用真字型：CI 跑在 Linux（沒有 Segoe UI），而且商用字型的度量不散布
#   （docs/font-metrics-licensing.md）。拿「跑的那台機器剛好有的字型」去凍數字，
#   等於讓凍結的表隨機器與 Windows 的字型改版漂動 —— CI 的 action-windows job 就是
#   為了這個只印像素、不斷言。
# ⚠ 跑 budget 不是 check：語料那些專案沒有翻譯，check 沒有東西可以量。
set -euo pipefail
OUT=$1; shift
HERE=$(cd "$(dirname "$0")/.." && pwd)
CORPUS=${XAMLFIT_CORPUS:-$HOME/.xamlfit-corpus}
EXE="$HERE/src/XamlFit.Cli/bin/Release/net10.0/xamlfit"
[ -x "$EXE" ] || EXE="$EXE.exe"
[ -x "$EXE" ] || { echo "找不到 $EXE —— 先 dotnet build XamlFit.slnx -c Release"; exit 2; }
METRICS="$HERE/samples/corpus/xamlfit.fonts.json"
mkdir -p "$OUT"
for dir in "$CORPUS"/*/; do
  name=$(basename "$dir")
  if [ $# -gt 0 ] && ! printf '%s\n' "$@" | grep -qx "$name"; then continue; fi
  # 先清掉上一輪的產出。這一輪對這個專案沒跑成功（當掉、寫不出報告）的話，舊的 .json
  # 留著就會被 corpus-freeze 當成這一輪量到的，然後印「沒有漂移」—— 假綠燈。
  # 清掉之後它會從輸出目錄消失，而那是 corpus-freeze 的「沒比到」在接的。
  rm -f "$OUT/$name.json" "$OUT/$name.txt"
  # 退出碼是判定結果，不是腳本失敗 —— 照跑完。它寫在報告的 exitCode 裡，
  # corpus-freeze 從那裡讀（不另外存一個 .exit 檔：那個檔會在跑掛掉時留著上一輪的值）。
  "$EXE" budget "$dir" --metrics "$METRICS" --json "$OUT/$name.json" > "$OUT/$name.txt" 2>&1 || true
done
echo "跑完 $(ls "$OUT"/*.json 2>/dev/null | wc -l) 份報告 → $OUT"
