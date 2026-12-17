#!/usr/bin/env bash
# 印出 CHANGELOG 某一版的段落，GitHub Release 用。bash scripts/release-notes.sh 0.1.0
# 沒有這一版、段落是空的、日期還寫 Unreleased：exit 1。release.yml 在推套件**之前**跑它 ——
# 套件推上 nuget.org 之後才發現 CHANGELOG 沒寫，就救不回來了。
#
# ⚠⚠ 兩段都讓 awk 自己讀檔，**不要改回 `tr -d '\r' < CHANGELOG.md | …`**。
#   那個寫法配 `set -o pipefail` 會在 CHANGELOG 超過管線緩衝（Linux 是 65536 位元組）的那天
#   開始固定失敗：下游（`head -n 1`、awk 的 `exit`）讀到要的那一行就關掉管線，而 `tr` 還有
#   剩下的位元組要寫 → SIGPIPE → `tr: write error: Broken pipe` → pipefail 把它變成 exit 1。
#   ⚠ 檔案小的時候 `tr` 整份塞得進緩衝、先寫完先退場，所以**完全不會發生** ——
#   這就是為什麼它過了很多次才在 2026-12-17 爆（XamlFit 的 CHANGELOG 到 90,808 位元組，
#   XamlA11y 當時 54,683 還在線下，但遲早會過）。而且本機（Git Bash）的緩衝比較大，
#   **本機重現不出來**：同一行在 Windows 上 exit 0、在 ubuntu 的 CI 上 exit 1。
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
ver=${1:?version}
head=$(awk -v k="## [$ver]" '{ gsub(/\r/, "") } index($0, k) { print; exit }' CHANGELOG.md)
[ -n "$head" ] || { echo "release-notes: no section for $ver in CHANGELOG.md" >&2; exit 1; }
[[ "$head" =~ ^##\ \[[0-9.]+\]\ -\ [0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] || { echo "release-notes: the heading of $ver has no date: $head" >&2; exit 1; }
body=$(awk -v h="$head" '{ gsub(/\r/, "") } $0 == h { on = 1; next } on && /^## \[/ { exit } on' CHANGELOG.md)
[[ "$body" =~ [^[:space:]] ]] || { echo "release-notes: the section of $ver is empty" >&2; exit 1; }
printf '%s\n' "$body"
