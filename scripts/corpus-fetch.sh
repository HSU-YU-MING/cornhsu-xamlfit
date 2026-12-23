#!/usr/bin/env bash
# 抓公開專案（docs/corpus.tsv，commit 釘死）：只要 XAML、.resx、.resw 與專案檔，sparse + partial clone。
#
#   scripts/corpus-fetch.sh [名稱…]
#
# 放在 ~/.xamlfit-corpus（或 XAMLFIT_CORPUS）。已經在那個 commit 的不重抓。
# ⚠ 只是讀文字：不建置、不執行裡面的任何東西。
# ⚠ 這份清單跟 XamlA11y 的 docs/corpus.tsv 是同一批專案、同一批 commit（刻意的：
#   四支要站在同一個位子，比較才有意義）。但**借跑不算守門** —— 要有自己的清單、
#   自己的凍結表，才擋得住這個 repo 的回歸（坑 188）。
set -uo pipefail
HERE=$(cd "$(dirname "$0")/.." && pwd)
CORPUS=${XAMLFIT_CORPUS:-$HOME/.xamlfit-corpus}
mkdir -p "$CORPUS"

# 要抓哪些檔。
# ⚠ **必須跟 src/XamlFit.Core/Xaml/XamlScanner.cs 的 XamlExtensions 同步**
#   （現在是 .xaml 與 .axaml）。改那邊就要改這裡，而且改完要**重跑一次完整語料，
#   確認差異真的出現** —— 少一種副檔名的時候，一個真正的 Avalonia 專案 clone 下來是空的，
#   然後語料會對一個它根本看不到的改動回報「沒有漂移」。**回綠不是結論，差異出現才是證據。**
#   （XamlContrast 1.13 真的踩過；XamlA11y 的 corpus-fetch.sh 有同一段。）
# ⚠ `.resx` 不是現在 corpus-run.sh 用得到的（它跑 budget、不帶 --resx，那些專案本來就沒有
#   翻譯），抓它是為了之後要量翻譯完整度時不用重抓 55 個 repo。
# ⚠ 一定要用陣列，不能用字串。字串展開（$PATTERNS 不加引號）在 bash 裡只做斷詞、**不做去引號**，
#   所以 git 會收到字面帶單引號的 '/**/*.xaml' —— 一個檔都配不到，然後整個語料靜靜地變空。
# ⚠ 專案檔（.csproj／.vbproj／.vcxproj、Directory.Build.props）是 WinUI 3 那一趟要的：WinUI 3 與 UWP 的 XAML
#   長得一樣，分得開的只有專案檔（XamlScanner.SeparateWinUi3）。沒抓的時候語料裡的 WinUI 3 專案（powertoys…）
#   全部被當成「認不出是哪一種」、點名不分析 —— 對 WinUI 的改動回報「沒有漂移」，而那是看不到，不是沒變。
#   專案檔也餵 XamlScanner.PackageVersions（WPF 佈景套件的版本），所以加進來之後 WPF 那邊也可能跟著變。
# ⚠ `.resw` 是 WinUI／UWP 的 x:Uid 那一段要的（坑 210）：沒抓的時候 x:Uid 的鍵全部找不到字，
#   語料對 .resw 的改動回報「沒有漂移」—— 那是看不到，不是沒變（2026-12-23 加，7 個專案 57 個檔）。
PATTERNS=('/**/*.xaml' '/**/*.axaml' '/**/*.resx' '/**/*.resw' '/**/*.csproj' '/**/*.vbproj' '/**/*.vcxproj' '/**/Directory.Build.props')
tail -n +2 "$HERE/docs/corpus.tsv" | tr -d '\r' | while IFS=$'\t' read -r name repo commit _; do
  if [ $# -gt 0 ] && ! printf '%s\n' "$@" | grep -qx "$name"; then continue; fi
  dir="$CORPUS/$name"
  mkdir -p "$dir"
  if [ ! -d "$dir/.git" ]; then
    git -C "$dir" init -q
    git -C "$dir" remote add origin "https://github.com/$repo"
    git -C "$dir" config extensions.partialClone origin
    git -C "$dir" config remote.origin.partialclonefilter blob:none
  fi
  # ⚠ 這一行每次都重設，而且刻意擺在「已經在這個 commit 就跳過」的**前面**：擺進上面那個
  #   init 守衛裡面的話，既有的 clone 永遠停在舊樣式，於是新加的副檔名在這台機器上
  #   「掃 0 個檔然後綠」—— 一個無法重現的綠燈。
  git -C "$dir" sparse-checkout set --no-cone "${PATTERNS[@]}"
  if [ "$(git -C "$dir" rev-parse HEAD 2>/dev/null)" = "$commit" ]; then echo "have $name"; continue; fi
  for try in 1 2 3; do
    git -C "$dir" fetch -q --depth 1 --filter=blob:none origin "$commit" 2>/dev/null &&
      git -C "$dir" -c core.longpaths=true -c advice.detachedHead=false checkout -q "$commit" 2>/dev/null && { echo "ok   $name"; break; }
    [ "$try" = 3 ] && echo "FAIL $name"
    sleep 5
  done
done
