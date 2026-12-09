#!/usr/bin/env bash
# XamlAudit 才是共用畫面格式的真相源。這裡的副本必須跟它逐位元組相同，否則四支工具
# 讀的是四種格式，而「共用」就只剩名字。JSON 沒有註解，副本上放不了說明，所以這條
# 紀律只能由這個腳本守：上游改了格式、這裡沒跟著換，CI 就會紅。
#
# 上游故意釘在 main 而不是某個 commit：釘住就永遠不會漂，也就永遠抓不到漂移。
#
# schema 跟共用樣本都要比。樣本是格式自己的回歸資料：改了欄位、沒改樣本，上游自己就會發現；
# 但樣本在上游改了而這裡沒跟著換時，這支工具的判定測試（MeasuredTextTests）會用舊樣本自我安慰。
#
# ⚠ expectations.json 也要比，而且它是這份副本裡最容易漂的一份：那張表寫的是四支工具對每個樣本
#   應該判成什麼，所以它會因為**別支工具**的進度而改。它一改，這支工具就該重新確認自己的答案
#   還對不對 —— 共用樣本的 theory 在測試裡刻意釘住上游寫的值，就是為了讓那個時刻紅一次。
set -euo pipefail

upstream=https://raw.githubusercontent.com/HSU-YU-MING/cornhsu-xaml-audit/main
temp=$(mktemp -d)
trap 'rm -rf "$temp"' EXIT
status=0

check() {
  local mine=$1 theirs=$2
  if ! curl -fsSL --retry 3 --retry-delay 2 "$upstream/$theirs" -o "$temp/upstream"; then
    echo "抓不到上游的 $theirs"
    status=1
    return
  fi
  if cmp -s "$mine" "$temp/upstream"; then
    echo "same $mine"
  else
    echo "DRIFT $mine 跟上游的 $theirs 不一樣"
    diff <(cat "$mine") <(cat "$temp/upstream") | head -20 || true
    status=1
  fi
}

check schemas/screen.schema.json schemas/screen.schema.json

for sample in samples/shared-screens/*.json; do
  check "$sample" "samples/screens/$(basename "$sample")"
done

if [ "$status" -ne 0 ]; then
  echo
  echo "改格式要把 XamlAudit 的原檔整份複製過來，四個消費者一起換。"
  exit 1
fi
echo ok
