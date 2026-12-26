# 公開介面清冊（2026-12-24 全面稽核）

這份是**從程式碼讀出來的**，不是從 README 抄的：每一格都對過 `src/`、`action.yml` 與 `scripts/`。
基準是 `main` 的 `842f43d`，對照最新的發版 tag `v0.16.0`。用途是給後面的稽核階段當對照表
（四支工具加 XamlAudit 講的是不是同一件事、哪裡會在什麼都沒檢查的時候亮綠燈）。

README 寫的是「該怎麼用」，這份寫的是「程式實際收什麼、吐什麼」。兩邊對不上的地方不寫在這裡。

---

## 0. 還沒發版的部分（`git diff v0.16.0..main`）

| 檔案 | 內容 | 會不會進套件 |
|---|---|---|
| `prototype/AvaloniaDesktop/`（新） | 在真的桌面視窗量 Avalonia 外框表（`fitdesktop <out> [--no-inter]`、`compare.cjs`）與 `facts/*.txt` 六份量測紀錄 | 不會（拋棄式工具，會開視窗） |
| `CLAUDE.md`／`AGENTS.md` | 坑 214 一列、驗收指令多一行 | 不會 |

**出貨的介面（CLI、Action、資料表、報告格式）在 v0.16.0 之後一個字都沒變。** 以下全部等於 v0.16.0。

---

## 1. 進入點（`src/XamlFit.Cli/Program.cs`）

第一個參數決定走哪裡。沒有參數：印用法、**exit 2**。

| 第一個參數 | 走到 | 要掃描根 | 備註 |
|---|---|---|---|
| `-h`、`--help`、`help` | `Usage.Print` | 否 | exit 0。子指令後面的 `--help` 是「unknown argument」exit 2 |
| `--version` | `CommonOptions.ToolVersion()` | 否 | 印 `AssemblyInformationalVersion` 去掉 `+` 之後的部分；沒有就是 `0.0.0-dev` |
| `--rules [--lang en\|zh-Hant]` | `Rules.Print` | 否 | 不讀設定檔；後面跟別的東西 exit 2；認不得的語言 exit 2 |
| `fonts export` | `FontsCommand.Export` | 否 | 自己的解析器（不走 `CommonOptions`） |
| `fonts list` | `FontsCommand.List` | 否 | 同上 |
| `budget <root>` | `BudgetCommand` | 是 | 匯出，不擋門 |
| `check <root>` | `CheckCommand` | 是 | 閘門 |
| `resources <root>` | `ResourcesCommand` | 是 | 只讀 `.resx` |
| `screen …` | `ScreenCommand` | 否（給了就 exit 2） | |
| `--screen <f> …` | `ScreenCommand`（傳整個 `args`） | 否 | 四件套共同寫法；錯誤訊息回使用者打的那個字 |
| 其他 | | | `unknown command: …`，exit 2 |

主控台一律設成 UTF-8（不帶 BOM）；設不了（沒有主控台）就照原樣。

---

## 2. 旗標

`budget`、`check`、`resources`、`screen` 共用 `CommonOptions.Parse`。規則：

- `--` 之後的第一個字一律是掃描根，再多一個是 `unexpected extra argument`（exit 2）。
- 以 `-` 開頭、不認得的字是 `unknown argument`（exit 2）。所以以 `-` 開頭的資料夾要寫在 `--` 後面。
- 要值的旗標，下一個字不存在或以 `--` 開頭就是 `<flag> needs a value`（exit 2）。
- 數字一律 `InvariantCulture`，`NaN`／`Infinity` 擋掉。
- 只屬於 budget 的（`--csv` `--csv-raw` `--sites`）給 check 是 exit 2；只屬於 check 的（`--baseline`
  `--write-baseline` `--pseudo` `--source-only` `--sarif` `--md` `--msbuild` `--fail-on`）給 budget 是 exit 2。
  `resources` 與 `screen` 用白名單（`UnsupportedFlag`），名單外的一律 exit 2。

| 旗標 | 值 | 預設 | budget | check | resources | screen | 驗證／備註 |
|---|---|---|:-:|:-:|:-:|:-:|---|
| `--csv` | 路徑 | 不寫 | ✓ | | | | |
| `--csv-raw` | — | 關 | ✓ | | | | 關掉公式中和（`= + - @`、Tab、CR 開頭加 `'`）；也套用在 `--sites` |
| `--sites` | 路徑 | 不寫 | ✓ | | | | |
| `--json` | 路徑 | 不寫 | ✓ | ✓ | | | |
| `--resx` | 資料夾，可重複 | 設定檔 `resx`；resources 預設是 `<root>` | ✓ | ✓ | ✓ | | budget／check：不存在是 exit 2（`--resx directory not found`）；resources：不存在或讀不到是 exit 3（`resource directory is missing or inaccessible`，記成不可信，不是用法錯誤）；給了旗標就不從設定檔補 |
| `--culture` | 名稱，可重複 | 全部找得到的；resources 是設定檔 `cultures` | | ✓ | ✓ | | check：沒有字串表的語言 exit 2；跟 `--source-only` 一起給是 exit 2（0.17.0 起；這份清冊當時寫的「被忽略」已過時） |
| `--metrics` | 路徑 | `<root>` 裡、再來目前資料夾的 `xamlfit.fonts.json.gz`／`.json`（兩個都有取較新的） | ✓ | ✓ | | ✓ | 明寫卻不存在是 exit 2；預設檔找不到不是錯誤（印 `no metrics file found`）：check 會因可解析率 0% 低於 60 落到 exit 3；budget 的下限預設是 0，所以仍是 exit 0（可解析率 0%，刻意的：budget 只匯出、不擋門） |
| `--config` | 路徑 | `<root>/xamlfit.config.json`（沒有就不用） | ✓ | ✓ | ✓ | | 明寫卻不存在是 exit 2 |
| `--min-coverage` | 0–100 | budget 0、check 60 | ✓ | ✓ | | | 可解析率（Resolution）下限，不是 Coverage |
| `--margin` | 0–100 | 5 | ✓ | ✓ | | | `tight` 的安全邊界（%） |
| `--default-font` | 家族名 | `Segoe UI`（或 `--source-culture` 推出來的） | ✓ | ✓ | | | |
| `--default-size` | 1–400 | 12 | ✓ | ✓ | | | |
| `--source-culture` | 文化名 | 無 | ✓ | ✓ | | | 只用來挑預設字型 |
| `--exclude` | 路徑片段，可重複 | 無（跟設定檔 `exclude` 取聯集） | ✓ | ✓ | | | 掃描篩選；不分大小寫 |
| `--only` | 檔或資料夾，可重複 | 無 | ✓ | ✓ | | | 報告篩選；全專案照舊掃；對不到任何檔是 exit 2；生效時印到 stderr |
| `--assume-default-theme` | — | 關 | ✓ | ✓ | | | |
| `--assume-window-min-width` | — | 關 | ✓ | ✓ | | | |
| `--popup-max-width` | 1–4000 DIP | 不檢查快顯 | ✓ | ✓ | | | |
| `--lang` | `en`\|`zh-Hant` | `en` | ✓ | ✓ | ✓ | ✓ | 大小寫嚴格；只動主控台與 Markdown |
| `--pseudo` | — | 關 | | ✓ | | | 永遠不擋門（finding 降一級）；跟 `--source-only` 互斥（exit 2） |
| `--source-only` | — | 關 | | ✓ | | | 只留中性語言的字串表 |
| `--fail-on` | `fail`\|`warn` | `fail` | | ✓ | ✓ | ✓（收下但沒有作用，印一行說明） | 其他值 exit 2 |
| `--baseline` | 路徑 | 無 | | ✓ | | | 不存在或讀不了 exit 2 |
| `--write-baseline` | 路徑 | 無 | | ✓ | | | 結果可信才寫、exit 0；不可信時不寫、**exit 3**；配 `--baseline` 或報告旗標是 exit 2（0.17.0 起；這份清冊當時是「寫完一律 exit 0」） |
| `--sarif` | 路徑 | 無 | | ✓ | | | |
| `--md` | 路徑 | 無 | | ✓ | | | |
| `--msbuild` | — | 關 | | ✓ | | | 診斷走 stdout |
| `--screen` | 路徑，可重複 | 必填 | | | | ✓ | 同一個檔給兩次 exit 2 |
| `--expect-fingerprint` | 路徑 | 必填 | | | | ✓ | |
| `--expectations` | 路徑 | 必填 | | | | ✓ | |
| `--tolerance` | 0–100 DIP | 0.5 | | | | ✓ | |

### `fonts export`（自己的解析器，沒有 `--`、沒有 `--help`）

| 旗標 | 預設 | 備註 |
|---|---|---|
| `--from <檔或資料夾>`，可重複 | 系統字型資料夾（Windows：`%WINDIR%\Fonts`；其他：`/usr/share/fonts`、`/Library/Fonts`、`/System/Library/Fonts` 第一個存在的） | 資料夾只看第一層的 `.ttf` `.otf` `.ttc`；不存在是 exit 2 |
| `--family <名稱>`，可重複 | 全部（但 `Segoe UI Variable` 預設不匯出，要明寫） | 全部都沒對到是 exit 2；只對到一部分時點名沒對到的那幾個（0.17.0 起；這份清冊當時是「沒有提示」） |
| `--out <路徑>` | `xamlfit.fonts.json.gz` | 不是 `.gz` 結尾就寫純 JSON；資料夾不存在是 exit 2，不替使用者建（0.17.0 起；這份清冊當時是「會建目錄」） |
| `--merge` | 關 | 讀不了既有檔是 exit 2 |
| `--hinted` | 關 | 非 Windows 是 exit 2 |

讀不了的字型檔靜靜跳過（計數印在最後）。`--out` 寫不進去是 exit 2、印一句話（0.17.0 起；這份清冊當時是**未處理的例外**——
`--json` 等報告輸出走 `Pipeline.TryWrite`，這一條當時沒有）。

### `fonts list`

`--metrics <路徑>`，預設**只找目前資料夾**（不是 `<root>`）。不存在或讀不了 exit 2。印 schemaVersion、產生者、日期、每個家族的字面。

---

## 3. 退出碼，逐條原因

契約（`Program.cs` 檔頭，「1.0 凍結」）：0 通過、1 有達到門檻的違規、2 用法／設定／輸入錯誤、3 結果不可信。

### `check`（`CheckCommand.DecideExit`，順序就是語意）

1. exit 2：解析錯誤、foreign flag、沒有 root、root 不是資料夾、設定檔問題、`--resx` 不存在、`--baseline` 不存在、
   度量檔讀不了、`--only` 對不到、`--source-only` 加 `--pseudo`、沒有任何字串表又不是 `--pseudo`／`--source-only`、
   `--culture` 沒有字串表、輸出檔寫不進去、baseline 讀不了。
2. `--write-baseline`：寫完 exit 0（在下面所有閘門之前）。
3. exit 3：看得懂的方言不到全部 XAML 的 10%（`MinAnalysedShare`，不給調）→ 沒有可在地化的位置 →
   Resolution 低於 `--min-coverage` → 量到 0 筆 → 有譯文卻一筆譯文都沒量到 → 某個語言整批都量不可靠。
4. exit 1：報出來（扣掉 baseline）的 finding 有達到 `--fail-on` 的。
5. exit 0。
6. 最後：某個語言的系統預設字型不在度量檔裡（整批沒檢查）時，0 或 1 改成 3。

### `budget`

exit 2 同上一組的前半；exit 3：方言不到 10%、沒有可在地化的位置、Resolution 低於 `--min-coverage`（預設 0，所以通常不會）；否則 0。
永遠不回 1。

### `resources`

輸入錯誤（`.resx` 讀不了）→ 2；不完整（列出的資料夾沒有 `.resx`、配不成對、沒有來源語言、同一語言兩個檔、沒有東西可比）→ 3；
有達到 `--fail-on` 的 finding → 1；否則 0。

### `screen`／`--screen`

2：參數、檔案讀不了、JSON 壞、格式版本讀不懂、已知欄位無效、情境清單形狀不對、度量檔讀不了。
3：任何一份指紋對不上 → 情境清單的 `scenario` 跟畫面資料不同 → 有重算對不上帳的 → 一個都沒判出來。
1：有 `text-clipped`、`text-overflows` 或 `text-taller-than-visible`。否則 0。

### `fonts`

`fonts` 不帶子指令、未知子指令、未知旗標、找不到檔、抽不到任何度量 → 2；成功 0。

---

## 4. 輸出

stdout 放結果，stderr 放「工具沒看到什麼」與錯誤。印出的使用者文字一律經過 `ConsoleSafe`
（控制字元與 U+2028/2029 跳脫、`##vso[`／`##[` 拆掉）。

### 4.1 `budget --csv`

三行 `#` 開頭的說明（第三行只在公式中和開著時出現），然後表頭：

`key,limit_px,limit_chars,status,font,size,binding_site,source,source_px,headroom_px,fits_expanded,expansion,sites,measured_sites,backend,warning`

`status`：`measured`、`wraps`、`no-declared-limit`、`not-analysed`（沒有空白）。`fits_expanded`：`yes`／`no`／空。

### 4.2 `budget --sites`

`file,line,element,source,status,available_px,bound,font,size,weight,wrap,key,text,reason`

`status`：`data-bound`、`symbol-only`、`suppressed`、`measured`、`no-declared-limit`、`in-template`、`drawn-by-windows`、`blocked`。
`wrap` 多一種 `nowrap(defeated)`。

### 4.3 `budget --json`（`BudgetReport.SchemaVersion = 1`）

頂層：`schemaVersion`、`toolVersion`、`mode: "budget"`、`exitCode`、`summary`、`budgets[]`。

`summary`：`files` `parseErrors` `textSites` `localizableSites` `symbolOnlySites` `measuredSites` `blockedSites`
`noDeclaredLimitSites` `inTemplateSites` `drawnByWindowsSites` `blockedReasons[{reason,sites}]`
`undeclaredChrome[{element,sites}]` `foreignFiles[{dialect,files}]`
`externalThemes[{theme,declaredIn,scope,measured,note}]` `resolution` `coverage` `strings` `measuredStrings`
`noDeclaredLimitStrings` `wrappingStrings` `notAnalysedStrings` `suppressed` `missingFonts` `chromeTheme`。

`budgets[]`：`key` `text` `status` `limitPx` `limitChars` `bindingSite` `font` `fontSize` `sourceWidthPx` `headroomPx`
`fitsWhenExpanded` `expansionFactor` `sites` `measuredSites` `backend` `warning`。null 的欄位不寫。

### 4.4 `check --json`（`CheckReport.SchemaVersion = 1`）

頂層：`schemaVersion`、`toolVersion`、`mode`（`check`／`check-pseudo`）、`exitCode`、`summary`、`findings[]`。

`summary` 除了 budget 那組位置計數（沒有 `textSites` 與字串計數），另有：`stringsWithBudget` `cultures`
`measurements` `translatedMeasurements` `notJudgedUnreliable` `unreliableReasons[{culture,reason,count}]`
`uncoveredCodepoints[{codepoint,count}]` `notJudgedPlaceholders` `noSourceText` `missingTranslations` `suppressed`
`missingFonts` `chromeTheme` `counts{kind:n}` `reportedAfterBaseline`。

`findings[]`：`kind` `severity` `key` `culture` `text` `site` `limitPx` `actualPx` `overflowPx` `warning`
（翻譯完整度那幾種沒有像素欄位：不寫，不是 0）。

判定代號：`overflow` `trimmed` `vertical-clip` `reflow` `tight` `missing-translation` `placeholder-mismatch`
`hard-coded-text` `missing-resource-file`（最後一種只有 `resources` 會出）。嚴重度：`fail` `warn` `info`。

### 4.5 `check --sarif`

SARIF 2.1.0。頂層鍵是 `version`、**`schema`**（不是 `$schema`）、`runs`。`tool.driver`：`name: XamlFit`、
`informationUri`、`version`、`rules[]`（`id` `name` `shortDescription` `fullDescription` `defaultConfiguration.level`）。
規則清單來自 `Rules.SarifKinds`：九種扣掉 `reflow`、`hard-coded-text`、`missing-resource-file`。
結果的 `level`：fail → `error`，其他 → `warning`；`artifactLocation.uri` 是 root 相對、正斜線、**沒有 URI 編碼**
（Action 那一步再編）。

### 4.6 `check --md`

`## XamlFit — text-fit check`、判定行（✅ PASS／❌ FAIL／⚠️ NOT TRUSTWORTHY）、計數與 Resolution、
語言或 `--pseudo` 模式、「看不到的東西」放最前面、每個嚴重度最多 50 列。repo 來的字串一律進 code span。

### 4.7 `check --msbuild`

stdout，每筆 warn 以上一行：`<完整路徑>(<行>,1): error XF0001: …`（達到門檻）或 `warning XF0002: …`；
exit 3 時多一行 `XamlFit : error XF0003: …`。info 不輸出。

### 4.8 baseline（`--write-baseline`／`--baseline`）

`{ "keyVersion": 1, "generatedOn": "yyyy-MM-dd", "known": [ … ] }`，鍵是 `kind|culture|檔案|key`（沒有行號、沒有像素）。
`keyVersion` 比 1 大就拒絕（exit 2）。

### 4.9 `--rules`

兩段（量得到寬度的、翻譯完整度）每條印代號、預設嚴重度、`[json only]`（不進 SARIF 的三種）、一行說明；
再印嚴重度意思、目前的 `tight` 邊界（預設值，不讀設定檔）、SARIF 看不到哪些、框架、MAUI 不做的理由、退出碼。

### 4.10 `screen` 的主控台

`xamlfit screen — N theme(s)`、判出／沒量到的數量、每筆違規（`text-clipped`、`text-overflows`、
`text-taller-than-visible`）、對不上帳的（`measurement-disagrees`）、被允許的省略號數、沒量到的理由計數
（`no-text-section` `no-policy` `unverified-fit` `unverified-height` `clipped-elsewhere`）、判出比例。
**沒有 JSON、SARIF、Markdown 輸出。**

### 4.11 度量檔（`fonts export` 寫、其他指令讀）

gzip 或純 JSON，`schemaVersion` 2（讀到比 2 新的拒絕），帶 `generatedBy`、`generatedOn`、`fonts[]`、`installedFamilies`
（只留解析用得到的家族名）。內容是 advance width、字距、塑形後的字寬，`--hinted` 再加 GDI 8–48 px 的整數寬度。

---

## 5. 設定檔 `xamlfit.config.json`（`FitConfig`）

允許註解與尾逗號；不認得的屬性名、範圍外的值、空字串一律 exit 2 並點名欄位。相對路徑相對於設定檔。
**旗標永遠蓋過設定檔**；清單型（`resx`、`cultures`）給了旗標就整個不從設定檔補；`exclude` 例外，取聯集。

| 欄位 | 型別／範圍 | 對應旗標 | 誰會用 |
|---|---|---|---|
| `schemaVersion` | int，>1 拒絕 | — | 全部 |
| `defaultFontFamily` | 非空字串 | `--default-font` | budget、check |
| `defaultFontSize` | 1–400 | `--default-size` | budget、check |
| `marginPercent` | 0–100 | `--margin` | budget、check |
| `minCoverage` | 0–100 | `--min-coverage` | budget、check |
| `metrics` | 路徑 | `--metrics` | budget、check |
| `exclude` | 字串陣列 | `--exclude`（聯集） | budget、check（resources 讀進來但不用） |
| `resx` | 路徑陣列 | `--resx` | budget、check、resources |
| `cultures` | 字串陣列 | `--culture` | check、resources |
| `sourceCulture` | 非空字串 | `--source-culture` | budget、check |
| `elementLanguage` | 語言代號或 `"culture"` | — | budget、check |
| `defaultFontByCulture` | `{文化: 家族}` | — | budget、check |
| `chrome` | `{元素: 0–2000}`，鍵不可帶前綴 | — | budget、check |
| `treatAs` | `{元素: 元素}` | — | budget、check |
| `gridPanels` | `{元素: {columnCount, starColumns, autoLayoutColumns}}`，至少 columnCount 或 autoLayoutColumns | — | budget、check |
| `controlWidths` | `{元素: (0,4000]}` | — | budget、check |
| `hiddenScrollBars` | x:Name 陣列 | — | budget、check |
| `displayScales` | 0.5–5 的陣列，不可空 | — | budget、check（預設 1、1.25、1.5、1.75、2） |
| `absentFonts` | 字串陣列 | — | budget、check |
| `assumeDefaultTheme` | bool | `--assume-default-theme` | budget、check |
| `assumeWindowMinWidth` | bool | `--assume-window-min-width` | budget、check |
| `popupMaxWidth` | 1–4000 | `--popup-max-width` | budget、check |
| `windowTitleBar` | 只收 `"windows11"` | — | budget、check |
| `visibilityConverters` | `{鍵: bool}` | — | budget、check |
| `avalonia.defaultFontFamily` | 非空字串 | — | budget、check（沒寫就不分析 Avalonia） |

**沒有 `failOn` 欄位**（寫了會被當成打錯字、exit 2）。`screen` 不讀設定檔。

---

## 6. `screen` 讀的三種檔（`src/XamlFit.Core/Measured/`）

- **畫面資料**：照嵌入的 `schemas/screen.schema.json`（`screenFormatVersion` const 1）驗證；重複屬性拒絕。
  讀 `runId`、`combination`（platform、language、theme、scenario、controlState、translationMode、size、scale）、
  `fingerprint`、`controls[].id`、`controls[].text`（text、continuation、fontFamily、fontSize、fontWeight、
  resolvedFontRuns、requiredWidth、actualWidth、actualHeight、lineCount、clipped、availableHeight 選填）。
- **期望指紋**：驗證後正規化（鍵排序）整串比對。
- **情境清單**：只讀 `scenario`、`requiredControls`（只驗格式）、`controls{id: {ellipsisAllowed, singleLine}}`
  （兩個都必填）。判定只用到 `scenario` 與 `ellipsisAllowed`。`scenarioFormatVersion`、`requiredRules`、
  `samples`、`textContrast` 不讀；`schemas/scenario.schema.json` 沒有嵌入、程式不拿它驗證（只有漂移腳本比對它）。

---

## 7. 環境變數

| 變數 | 誰讀 | 作用 |
|---|---|---|
| `XAMLFIT_DEBUG` | `fonts export`（含 Indic、蒙古文匯出） | 印每支字型的耗時與讀不了的字型例外 |
| `XAMLFIT_ARABIC_SELFCHECK` | `fonts export` | 印阿拉伯文自我檢查 |
| `XAMLFIT_INDIC_TRACE` | `fonts export` | 以 `;` 分隔的鍵，印 Indic 叢集追蹤 |
| `XAMLFIT_MONGOLIAN_WHY` | `fonts export` | 印把蒙古文鍵撐到最大的上下文 |
| `GITHUB_ACTIONS` | 建置（`Directory.Build.props`） | `ContinuousIntegrationBuild` |

分析指令（budget／check／resources／screen）不讀任何環境變數。

---

## 8. 讀與寫的檔案

讀：`<root>` 底下（跳過 `.` 開頭、`bin`、`obj`、`node_modules`）的 `.xaml` 與 `.axaml`；XAML 字串字典；`--resx` 的 `.resx`（遞迴）；
`.resw`；往上最近的專案檔（`.csproj` `.vbproj` `.vcxproj`）、`.props` `.targets` `packages.config` `Directory.Build.props`（認 WinUI／UWP 與套件版本）；
`App.xaml`／`App.axaml`；設定檔、度量檔、baseline、三種 screen 輸入。

寫：只寫使用者給的路徑（`--csv` `--sites` `--json` `--sarif` `--md` `--write-baseline`、`fonts export --out`）。
報告輸出不替使用者建目錄、寫不進去是 exit 2；`fonts export --out` 也一樣（0.17.0 起；這份清冊當時寫的是「會建目錄」）。

嵌入資源（隨套件走）：`control-chrome.json`、`font-fallback.json`、`theme-chrome.json`、`avalonia-{fluent,simple,semi}-chrome.json`、
`winui-chrome.json`、`uwp-chrome.json`、`uwp-winui27-chrome.json`、`uwp-winui28-chrome.json`、`avalonia-inter.fonts.json.gz`（Inter，OFL）、
`screen.schema.json`。`data/` 有前四張的副本（`DataFileTests` 比對）。

### 抑制註解

`<!-- xamlfit-ignore: <理由> -->` 套在下一個元素；理由必填；中間可以隔別的註解，不能隔被註解掉的元素或文字。
不合格的不套用、計數印在 stderr。

---

## 9. GitHub Action（`action.yml`，composite）

### inputs（`ActionContractTests` 凍結這個清單與順序）

| input | 預設 | 驗證（Validate inputs，exit 2） | 傳給 CLI |
|---|---|---|---|
| `root` | 必填 | 不可換行、不可 `-` 開頭 | `-- "$XF_ROOT"`（放最後） |
| `working-directory` | `.` | 不可換行 | step 的 working-directory |
| `version` | 空（最新版） | 不可換行 | `dotnet tool install --tool-path "$RUNNER_TEMP/xamlfit-tool" … [--version]` |
| `resx` | 空 | 不可換行、不可 `-` 開頭 | `--resx`（只收一個） |
| `pseudo` | `false` | `true`／`false` | `--pseudo` |
| `metrics` | 空 | 不可換行、不可 `-` 開頭、不可跟 `export-fonts` 同時 | `--metrics` |
| `export-fonts` | 空 | 只限 Windows runner、逗號分隔至少一個、不可 `-` 開頭 | 先跑 `fonts export --family … --out $RUNNER_TEMP/xamlfit-fonts/…`，再當 `--metrics` |
| `config` | 空 | 不可換行、不可 `-` 開頭 | `--config` |
| `baseline` | 空 | 不可換行、不可 `-` 開頭 | `--baseline` |
| `fail-on` | 空 | 空、`fail`、`warn` | 非空才 `--fail-on` |
| `min-coverage` | 空 | 數字或空（範圍交給 CLI） | 非空才 `--min-coverage` |
| `comment` | `true` | `true`／`false` | — |
| `upload-report` | `true` | `true`／`false` | — |
| `sarif` | `false` | `true`／`false` | `--sarif $RUNNER_TEMP/xamlfit.sarif` |
| `artifact-name` | `xamlfit-report` | `[A-Za-z0-9._-]{1,100}`、不以 `-` 開頭、不全是點 | — |

**沒有 outputs。** 永遠只跑 `check`，而且固定帶 `--json "$RUNNER_TEMP/xamlfit-report.json" --md "$RUNNER_TEMP/xamlfit-report.md"`。
Action 不提供 `budget`、`resources`、`screen`、`--lang`、`--exclude`、`--only`、`--culture`、`--source-only`、多個 `--resx`。

### steps（順序）

1. Validate inputs（先刪掉上一次留在 `$RUNNER_TEMP` 的三份報告）
2. Setup .NET（`actions/setup-dotnet` 釘 SHA，10.0.x）
3. Install XamlFit（`--tool-path`，不裝全域）
4. Export the runner's fonts（只在 `export-fonts` 非空）
5. Run check（`set +e`；CLI 輸出包在隨機 token 的 `::stop-commands::` 裡；退出碼寫進 step output `exit`）
6. Discard the exported metrics（`always()`）
7. Comment report on PR（只在 `pull_request` 且 `comment: true`；`continue-on-error`；以 `<!-- artifact-name -->` 找 `github-actions[bot]` 自己的留言更新；超過 60000 bytes 截在整行上）
8. Annotate findings（`always()`；jq 產生 `::error`／`::warning`／`::notice`；jq 失敗被 `|| true` 吞掉）
9. Make SARIF paths repo-relative（`sarif: true`；每一段 `@uri` 編碼）
10. Upload SARIF（`github/codeql-action/upload-sarif` 釘 SHA；`continue-on-error`；非預設 artifact-name 時當 category）
11. Upload report（`actions/upload-artifact` 釘 SHA；JSON 與 Markdown；`if-no-files-found: ignore`）
12. Enforce gate（`exit "$XF_EXIT"`）

讀的環境變數：`RUNNER_TEMP` `RUNNER_OS` `GITHUB_WORKSPACE` `GITHUB_REPOSITORY` `GITHUB_OUTPUT`，留言那一步用 `GH_TOKEN`（`github.token`）。
寫的檔：`$RUNNER_TEMP/xamlfit-tool/`、`xamlfit-fonts/`（用完刪）、`xamlfit-report.json`、`xamlfit-report.md`、`xamlfit.sarif`、`xamlfit-comment.md`。

---

## 10. 腳本與 CI

| 腳本 | 誰跑 | 做什麼 | 要網路 |
|---|---|---|---|
| `scripts/verify-demo.sh` | ci、release | 示範專案 exit 1、每種判定的計數 | 否 |
| `scripts/verify-budget.sh` | ci、release | budget exit 0、CSV 每列都有 status | 否 |
| `scripts/verify-cli.sh` | ci、release | 143 條 CLI 路徑的退出碼與幾句輸出 | 否（要 node） |
| `scripts/verify-readme-facts.sh [--update]` | ci | 兩份 README 釘的版本 = CHANGELOG 最新版 | 否 |
| `scripts/verify-shared-format.sh` | ci | `schemas/*.json` 與 `samples/shared-screens/` 跟 XamlAudit `main` 逐位元組比 | **是** |
| `scripts/release-notes.sh <版本>` | ci、release | 從 CHANGELOG 抽一段 | 否 |
| `scripts/corpus-fetch.sh` | 手動 | clone 55 個公開專案 | **是** |
| `scripts/corpus-run.sh <out>` | 手動 | 每個專案跑 budget 出 JSON | 否（要先 fetch） |
| `scripts/corpus-freeze.mjs <out> [--update]` | 手動 | 比對 `docs/corpus.tsv`、`docs/corpus-reasons.tsv`；0 同、1 漂、2 跑不起來 | 否 |
| `scripts/make-icon.py` | 手動 | 產生 icon | 否 |

`ci.yml` 的 job：`format`（`dotnet format --verify-no-changes`）、`build`（建置、測試、globalization-invariant 再測一次、上面前六支腳本）、
`action`（用這個分支打包的 CLI 跑 Action：示範專案要紅、`fail-on: Warn` 要被拒、Linux 上的 `export-fonts` 要被拒）、
`action-windows`（`export-fonts: Segoe UI` 要量到德文 Save 溢出、度量檔要刪掉、workspace 不能被寫）、`windows`（測試）。

---

## 11. 這次在本機驗不了的

- `scripts/verify-shared-format.sh` 跟上游 `main` 比（要網路）；改拿本機 XamlAudit 的 `HEAD`（`27ecccf`）逐檔比，十份都相同。
- 語料（`corpus-fetch.sh` 要網路）。
- `prototype/` 底下所有 oracle（會開視窗）。
- Action 本身（要 GitHub runner）。單元測試本機略過 2 個：`ActionPathTests.The_steps_write_the_repository_path` 要 `jq`（本機沒有），
  `UwpMeasureTests.An_app_reached_through_a_linked_folder_is_not_read` 要建符號連結（跟 CLAUDE.md 的「各略過 1 個」一致）。
- `fonts export --hinted` 與任何會產生 Segoe UI 度量的動作（授權）。
