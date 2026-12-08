# 純資源範例（沒有任何 XAML）

2026-12-03 第一天實測留下來的資料，從 demo 的中性資源檔起步、自製日文譯文。
給**純資源檢查入口**當驗收素材用（見 `docs/跨平台開工指令.md` 第 1 段）。

兩個目錄的 `Strings.resx` 完全相同，差別只在日文檔：

| 目錄 | 日文檔 | 預期診斷 |
|---|---|---|
| `missing-ja/` | 少了 `Save` | `missing-translation`（warn）、ja／Save，來源是 `Strings.resx` 第 3 行 |
| `restored/` | `Save` = 保存 | 漏翻警告消失 |

## 今天用既有的 check 跑會發生什麼

```bash
for c in missing-ja restored; do
  dotnet run -c Release --project src/XamlFit.Cli -- check samples/resx-only/$c \
    --resx samples/resx-only/$c --metrics samples/demo/xamlfit.fonts.json --fail-on warn
  echo "$c exit=$?"
done
```

**兩次都是 exit 3**，而且兩次都報得出譯文的差異。3 是對的：這個目錄裡沒有可本地化的文字位置，
`check` 的退出碼契約把「結果不可信」排在「有沒有 finding」前面（`CheckCommand.cs:296` 的註解）。

所以這組資料證明的是：**翻譯比對已經能用，缺的是一個不需要畫面位置也能下判定的入口。**
示範字型檔也沒有日文的預設字型——純資源入口不該需要度量檔。

## 新入口的預期

```bash
for c in missing-ja restored; do
  dotnet run -c Release --project src/XamlFit.Cli -- resources samples/resx-only/$c --fail-on warn
  echo "$c exit=$?"
done
```

| 目錄 | 選擇「警告即阻擋」時 |
|---|---|
| `missing-ja/` | 1 |
| `restored/` | 0 |

⚠ 這兩個數字**不可以靠拿掉 exit 3 換來**。新入口要有自己的不可信條件
（設定裡列了卻一個檔都讀不到、資源家族配對不出來），而且預設不要讓漏翻擋 build
（坑 152：漏翻是 warn，只有 `placeholder-mismatch` 的 fail 擋預設 gate）。
