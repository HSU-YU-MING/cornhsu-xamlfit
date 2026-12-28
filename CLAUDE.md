# XamlFit — 給接手的人

一句話：**不開 App 就算出每個文字位置有多少像素** —— 翻譯之前給約束（`budget`），
翻譯之後擋溢出（`check`）。

**界線在「誰去跑」，不在「資料從哪來」。XamlFit 自己不啟動、不驅動、不注入任何 App**
（`ROADMAP.md`「明確不做」第一條，那條不會變：競品要你把專案交給它跑，這支不會）。
量測結果可以是別人的測試跑出來、匯出給它讀的 —— 那是第二種入口，不是它自己去跑。
匯出來的資料一律要帶指紋，見憲法第 1 條。

**`schemas/screen.schema.json` 是別人的檔案，不要在這裡改。** 共用畫面格式的真相源在
`cornhsu-xaml-audit`，這份是逐位元組相同的副本，`scripts/verify-shared-format.sh`（CI 會跑）
拿上游的 main 比對，漂了就紅。`samples/shared-screens/` 的八個樣本也一樣（同一個腳本一起比），
`.gitattributes` 把它們釘成 LF —— 不釘的話 Windows 重新 clone 之後工作副本變 CRLF，那個比對會假紅。
要改格式就去那個 repo 改，四個消費者一起換。

⚠ §2 的畫面量測入口（`xamlfit screen`）**已經寫了**（2026-12-09）。開工指令的「相依」那段說
「格式定稿前不要開始寫讀取器」，而格式還沒定稿（XamlAudit 的 1.8 要第二個產出端，而那第二支
必須自己能從 WPF 專案匯出）。但 2026-12-09 查證之後那條的意思窄了一圈：**定稿擋的是格式還會
不會變，不是能不能發版。** 擋住消費端的是版本閘門 —— `screenFormatVersion` 在 schema 裡是
`{"const": 1}`，四支工具都實作了 `const`，手改成 2 的檔案四支一律 exit 2 說讀不懂（實跑過）。
「四支各自長出不一樣的欄位」那個風險由逐位元組的副本加 CI 漂移檢查擋住，四支也都照同一份
schema 讀。所以是刻意走在前面，不是忘了那一條 —— 代價寫在 README 的「還缺什麼」：
容差 2026-12-09 校準過、那 16 筆的系統誤差也修掉了（坑 183、184），但 0.5 不是驗證過的安全值。高度 2026-12-15 起判得出來了（格式 1.5 的 `availableHeight`，兩支產出端都寫了）。

第二支產出端在 `prototype/CorpusRender`（`ScreenOut.cs`，`screen` 欄位）。做這件事本身就查出
1.8 第 2 條要查的那種事：**只會算寬度的產出端填不出 `clipped`**（格式必填），因為坑 86 不准
從寬度推論被裁。理由寫在那個檔的檔頭。

完整設計在 `XamlFit專案規畫書.md`；閘門與實查數據在 `docs/`。
這份只記**踩過的坑**，而且每一條都有實查來源。

---

## 憲法

1. **靜態分析 + 全量掃描 + CI 退出碼。** 跟 XamlContrast、XamlKeys 同一條。
   ⚠ 「靜態」指的是**這支工具自己不跑 App**，不是「只准讀 XAML」。量測結果也可以由別人的測試
   匯出給它讀（共用的畫面資料格式住在 `XamlAudit`：`schemas/screen.schema.json`）。
   匯出來的那種**一律要帶指紋** —— 哪個 commit、哪個匯出器、四支工具各是哪一版、工作區乾不乾淨；
   **對不上就是不可信，不准當成量到了**（那就是第 2 條）。全量掃描與退出碼對兩種入口都一樣。
2. **「工具沒看到」與「看到了沒問題」必須分得開。** 量不到就要說量不到。
   最嚴重的失敗不是漏報，是**掃完說沒問題、上線被德文撐爆**。
3. **每條規則來自實查，而且實查的樣本必須包含非作者的專案。**
   （XamlContrast §8.3：四個自家專案覆蓋率 89~100%，八個公開專案合計 9.6%。）

---

## 不要「修正」的設計

### `NoDeclaredLimit` 不是「安全」，也不是「不可知」

它的意思是「分析範圍內查不到寬度上界」。執行期的視窗**有**寬度，所以它不能拿來宣稱安全；
但它也不是這次執行的失敗，所以**不進閘門的分母**。

M0 第一版把它當成覆蓋率的缺口，算出一個撐不住的「84% 覆蓋率」，後來撤回了
（`docs/M0-可量測比例調查.md` §4.5）。

### 閘門看 `Resolution` 不看 `Coverage`

`Coverage` 的分母是全部可在地化位置（含查不到上界的），那是靜態分析的天花板。
拿它當閘門會對每個專案開火，而**永遠開火的閘門會被關掉**。

`Resolution` = 量到的 ÷（量到的 + 卡住的）。只算「本來就該算得出數字卻卡住」的。

### 「不知道」不是「預設值」—— 這條是 M6 全面重讀的核心

凡是**有人設定了、但靜態讀不出來**的東西，一律把那個位置擋下來，不准當成沒設定：

- 綁定的 `Width`／`Margin`／`Padding`、專案外的樣式、被換掉而且拿不到的範本
- 不是 WPF 內建的控制項（`ui:Button` 的範本跟 `Button` 沒有關係）、表裡沒有的 WPF 元素
- 外部佈景底下的標準控制項、從宿主視窗繼承但各視窗不一致的字型
- 度量檔裡沒有的字型、`TextFormattingMode="Display"` 下沒有 hinting 寬度的像素大小

少扣內距 → 可用寬度偏大 → **漏報溢出**。把文字量窄也是同一個方向。
**不完整的數字比沒有數字危險，因為它錯在「看起來裝得下」那一邊。**

對應的出口是讓使用者**宣告**（設定檔的 `chrome`／`treatAs`／`absentFonts`／`defaultFontFamily`），
不是讓工具猜。報表結尾會點名哪些控制項的內距不明、各卡住幾個位置。

### 擋路者不立刻放棄

路上遇到算不下去的東西時繼續往上走：它上面如果根本沒有上界，答案仍然是 `NoDeclaredLimit`，不是 `Unmeasurable`。
否則可解析率的分母會被一堆「反正沒有上界」的位置灌水。細節在 `WidthResolver` 的類別說明。

### 每一條版面規則都要進 LayoutOracle

`prototype/LayoutOracle` 把同一段 XAML 交給真的 WPF 視窗與解析器，逐案比對。
**加新的版面規則之前先加案例。** M6 裡至少有三條規則是我照自己的理解寫完、測試也過了，
才被它指出理解本身是錯的（`ScrollBar Width="10"` 實際 16.8、Auto 欄不裁文字而是把後面的欄推出去、預設字型不是 Segoe UI）。

### `--pseudo` 的 finding 永遠降一級，永遠不擋 build

它報的是風險不是事實。拿猜測去擋別人的 PR，工具會被關掉。

### 膨脹率是分段表不是單一倍數

短字串膨脹最兇（`Save` → `Speichern` 是 +150%），而按鈕標籤正是最短的那一類。
而且這張表**只用來估算「大約幾個字」與 `--pseudo`，不參與 CI 判定**。

### baseline 的鍵不含行號、不含像素值

行號會隨無關的編輯漂移，像素值會隨 `fonts export` 重產而變。
任一進了鍵，一次格式化就讓整份 baseline 失效，然後使用者就把它關掉了。

---

## 實查踩過的坑

| # | 坑 | 後果 | 來源 |
|---|---|---|---|
| 1 | 文字位置**自己**是樣板化控制項時沒算 chrome（`<Button Content="Save"/>`） | `NeedsChrome` 從 19.1% 被低估成 1.8%，差十倍 | M0 |
| 2 | `Menu`／`TabControl`／`ToolBar` 被當成虛擬化清單 | 大量選單文字被丟進「不可知」 | M0 |
| 3 | 走到 `ItemsControl` 就中止，不往上找它自己的寬度 | 固定寬 ListBox 裡的項目整批進黑洞 | M0 |
| 4 | **快顯內容（`ContextMenu`／`ToolTip`／`Popup`）被當成受視窗寬度約束** | 給出完全錯誤的預算 | QuillNest `NoteEditorWindow.xaml:838` |
| 5 | 控制項名稱用精確比對，認不得 `MetroTabControl` | 第三方控制項庫整組漏掉。⚠ **M6 修正了當時的解法**：後綴比對只能用來判斷行為類別（它是分頁標籤、是清單）與「它是不是文字控制項」；拿來套內距的數字是錯的（見第 32 條之後） | MahApps；XamlContrast 也踩過同一個 |
| 6 | **`SizeToContent` 會讓視窗的 `Width` 失效** | 語料裡 46 個檔案同時寫了兩者 → 錯誤的預算 | 驗證者實跑 |
| 7 | **水平捲動的 `ScrollViewer` 讓上界失效**（文字可捲動不會被裁） | 語料 60 處 | 驗證者實跑 |
| 8 | **不解析 Style 的 Setter** | `SectionHint` 設 `FontSize=11`，用預設 12 去量，高估 9%，報出假的「已溢出 2.9px」 | QuillNest `WorkloadExportOptionsDialog.xaml:94` |
| 9 | 只認明寫的字型後備清單 | WPF 會做**系統層級自動後備**；不做的話真實專案的中文字串大量變成「量不到」。⚠ 當時的解法（度量檔裡其他字型依字母順序）是錯的，見第 49 條 | QuillNest |
| 10 | `{x:Static p:Strings.Save}` 的命名空間前綴讓 regex 比對失敗（`\w` 不含冒號） | **所有**資源字串被誤判成「綁資料」然後濾掉；示範專案第一次跑是 0 個位置 | 示範專案 |
| 11 | check 只量每個字串**最窄**的位置 | 同一字串在別處的 `vertical-clip` 漏掉 | 示範專案 |
| 12 | 純符號／數字（`→ ▲ : 00`）進了「最擠的位置」清單 | 最有用的欄位被雜訊佔滿 | QuillNest 實跑 |
| 13 | check 模式**不報解析錯誤** | 一個壞掉的 XAML 靜默消失 | 示範專案（XML 註解裡放了連續兩個減號） |
| 14 | 度量檔用 `JsonSerializer` 的 `WriteIndented` | Segoe UI 一支字型就 **2.1 MB**；改成手寫序列化後 494 KB。這個檔案要進使用者的 repo | M1 |
| 15 | 文化標籤只檢查「全是字母」 | `My.App.Strings.resx` 的 `Strings` 被當成文化 | 單元測試 |
| 17 | **未顯示的 `Window` 的版面不會傳遞** | GridOracle 第一版把案例包在 Window 裡，WPF 側全部回 0。直接量根元素 | Grid 驗收 |
| 18 | **程式碼 new 出來的控制項沒有視覺樹** | `VisualTreeHelper` 看到 0 個子元素，範本沒展開。要用 `XamlReader` 建樹 | ChromeGen |
| 19 | **深度優先找「內容宿主」會找錯** | TextBox 的樹是 border(300) → PART_ContentHost(298) → TextBoxView(294)；先撞到 298 算出 chrome=2，正確是 6。要分層找 | ChromeGen |
| 21 | **ComboBox 的 ContentPresenter 預設不拉伸** | 它的 ActualWidth 是「內容的寬」不是「可用區域的寬」。加 `HorizontalContentAlignment="Stretch"` 才量得到可用區域（300 → 272.2，chrome 27.8） | ChromeGen 第四種量法 |
| 23 | **ItemsControl 的探針把項目容器混進 chrome** | ListBox 量到 14.0（= 4.0 + ListBoxItem 的 10），解析器再扣一次 → 重複計算。要強制走 ItemsPresenter 那條路 | ChromeGen |
| 24 | **捲軸出不出現靜態不可知** | `VerticalScrollBarVisibility` 預設 Auto，取決於執行期項目數。選「假設它在」（誤報），不選「假設不在」（漏報）。寬度用 17.5（各種顯示縮放裡 DIP 值的上限），不是這台機器量到的 16.8 | ItemsControl 求解；M6 |
| 25 | **排除規則比對完整路徑** | 掃描根目錄位在 `.config` 或 `bin` 底下時（`C:\Users\x\.config\app`、`D:\bin\myproject`），**所有檔案都被排除**，然後吐 exit 3 不解釋為什麼。要比對**目錄名**並做目錄剪枝 | 跨平台稽核 |
| 26 | **`*.xaml` 在 Windows 不分大小寫、在 Linux 分** | 同一專案在 CI 上掃到的檔案比本機少，而且是靜默的。⚠ 語料 1,916 個檔全小寫，這個 bug **測不出來** —— 修它的理由是失敗模式（CI 比本機乾淨＝謊報健康），不是證據 | 跨平台稽核 |
| 27 | **`action.yml` 把輸入文字替換進 shell** | `${{ inputs.x }}` 是文字替換，帶引號或 `$()` 的輸入會變成可執行程式碼。要全部走 `env:` | action.yml 檢視 |
| 29 | **`--pseudo` 對資源引用的字串一筆都量不到** | 它只接受字面文字，但用 .resx 的專案正是主要使用者 —— 等於對目標受眾完全無效。要去中性語言的 .resx 取值 | CLI 煙霧測試 |
| 30 | **「量到 0 筆」回 exit 0** | 那等於在什麼都沒看的情況下說「沒問題」。原本的守衛刻意排除 --pseudo，而那正是最容易量到 0 的模式 | CLI 煙霧測試 |
| 31 | **設定檔在必填參數檢查之後才套用** | 設定檔裡寫了 `resx` 也永遠不生效，檢查會先把人擋掉 | CLI 煙霧測試 |
| 28 | ~~`set -e` 會因為 `[ -n ] &&` 條件為假而中止~~ | **這條是錯的，實測推翻。** `set -e` 不會因為 `&&` 清單的**條件部分**失敗而中止。留著免得下次又去修一個不存在的問題 | action.yml 檢視 |
| 22 | **ComboBoxItem 的 chrome 不該跟 ComboBox 的一起扣** | 項目內距只存在於展開的下拉清單；關起來的選取框沒有它。兩個都扣會多扣約 10 DIP（約 6%） | 語意檢視 |
| 20 | **M0 的「解 Grid 會推到 97.5%」是錯的** | 實測兩個專案完全沒改善（多數 Auto 欄裝綁資料的文字）；自家專案改善 25 個百分點，公開專案 0~5 —— 又一次取樣偏誤 | Grid 驗收 |
| 16 | ~~`{DynamicResource}` 式在地化沒支援~~ | **M6 已支援**（見第 41 條）。當時把它記成「v1 的範圍邊界，不是 bug」是低估了：這是真實 WPF 專案最主要的寫法 | 公開語料穩定性實跑 |

| 32 | **視窗邊框沒扣** | `Window.Width` 是外框寬；每個以視窗為上界的位置都高估 16 DIP。之前的對照程式只量根元素（沒 Show 過的 Window 沒有邊框），所以看不到 | LayoutOracle |
| 33 | **遇到第一個上界就停** | `Width="300"` 放在 100 寬的欄裡只看得到 100。每個上界都只是候選，取最小的 | LayoutOracle |
| 34 | **水平 StackPanel／DockPanel／UniformGrid 當成透明容器** | 每個子元素都以為自己有整個寬度 | LayoutOracle |
| 35 | **水平 StackPanel 與 Auto 欄裡 `Wrap` 不會換行** | WPF 用無限寬量子元素。報成 `reflow` 就是漏報 | LayoutOracle |
| 36 | **WPF 的預設字型跟著 Windows 語言走** | 繁中系統是 Microsoft JhengHei UI，拉丁字母寬 7%。對照程式也要用系統實際的字型，否則兄弟元素的寬度對不上 | LayoutOracle（這台機器） |
| 37 | **`ScrollBar Width="10"` 實際是 16.8** | 佈景的預設樣式設了 MinWidth，贏過比較窄的 Width | LayoutOracle |
| 38 | **樣式索引沒有作用域** | 別的視窗的 `Window.Resources` 被當成候選；QuillNest 每個 Border 的 Padding 都變成「讀不出來」 | QuillNest 實跑 |
| 39 | **同型別、互相以型別為基底的隱含樣式** | N 份互相把對方當基底，路徑數是 N 的階乘。只擋深度或只記錄走過的樣式都擋不住 | MaterialDesign 實跑（卡死） |
| 40 | **帶 `x:Class` 的根元素是子類別** | App.xaml 的 `<Style TargetType="Window">` 套不到它；`Themes/Generic.xaml` 的佈景樣式會 | ScreenToGif |
| 41 | **`{DynamicResource}` 字串被當成綁資料** | Playnite 1,038 處、ScreenToGif 1,540 處整批沒看到。取代舊的第 16 條 | 語料統計 |
| 42 | **`xml:space="preserve"` 會繼承** | 寫在字串字典的根元素上；只看元素自己會把 `&#x0d;` 換行吃掉，兩行當成一長行，連帶把旁邊的欄算窄 | 來源語言自我檢驗（ScreenToGif） |
| 43 | **UserControl 的字型來自宿主視窗** | 每個檔案各自從預設值算起，等於把整個 App 的字型設定丟掉 | 來源語言自我檢驗（MaterialDesign） |
| 44 | **字型的 name 表有好幾種語言** | msjh.ttc 的第一筆是「微軟正黑體」；要挑語言 0x0409 的 | 匯出後對不上 |
| 45 | **WinUI 與 WPF 的預設 xmlns 是同一個 URI** | 唯一可靠的記號是 `using:` 對 `clr-namespace:`；沒有記號的小檔案看鄰居 | WinUI-Gallery |
| 46 | **寫檔時自動建立目錄** | Git Bash 下 `/tmp/x/out.json` 被 .NET 當成目前磁碟根目錄底下的 `\tmp\x`，於是在 D 槽根目錄建出目錄樹。不替使用者建目錄 | CLI 煙霧測試 |
| 47 | **Bash 的 heredoc 會吃掉反斜線、太長會被截斷** | 寫程式碼檔一律用 Write 工具；要改既有檔案就寫一支 `.js` 用 `split/join` 取代，找不到錨點要報錯 | 這一輪反覆踩到 |
| 48 | **`XamlReader.Parse` 會刪掉單獨的 `&#x0d;`，編譯後的 BAML 會保留** | 執行期載入的對照程式看到一行、真的 App 是兩行。CorpusRender 要先把單獨的 CR 換成 LF 來模擬 BAML | CorpusRender |
| 49 | **WPF 怎麼補字型畫不出來的字** | 先找**同家族的其他字面**（正黑體 UI 的 Regular 沒有西里爾字母、Light 有），再照 `GlobalUserInterface.CompositeFont`，而且看**元素的 Language**（預設 en-US），不看 Windows 的語言。依字母順序挑字型讓日文假名寬了 40%；沒找同家族字面讓烏克蘭文少算 13.6 px（高估） | CorpusRender、LayoutOracle `--probe` |
| 50 | **Linux CI 常開 globalization-invariant 模式** | `CultureInfo.GetCultureInfo("zh-TW")` 會丟例外。執行路徑上不能靠文化資料庫做判斷；測試要切文化時先 try/catch。每次改到語言相關的程式都要用 `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` 再跑一次測試 | invariant 模式重跑 |
| 51 | **舊式底線語言碼（`sr_SP`、`pt_BR`）** | .NET 不認得 `sr-SP`，被當成中性語言，整個語言默默沒檢查。用 `ResxReader.LooksLikeCultureTag` | Playnite |
| 52 | **水平排列依文件順序分寬度** | 前面的先拿、後面的被擠出去。把一整排一起算是 111 筆誤報、43 筆漏報。check 用 `RowSharing.Preceding` | CorpusRender（Playnite） |
| 53 | **側邊頁籤要先套範本的觸發器** | 專案自己的 TabControl 範本靠 `TabStripPlacement` 觸發器把標籤列移到 Auto 欄；靜態讀範本只看得到上方的排法，58 個位置高估。現在先套觸發器（只套這個屬性、只接受「設範本裡具名元素的屬性」），標籤列 = 最寬的「標題 + TabItem 範本的標題 chrome」。WPF 預設範本（選取的標籤用負邊距放大）沒建模，維持不知道 | Playnite、LayoutOracle「side tabs」 |
| 54 | **專案自己的 Window 子類別也有邊框；`WindowChrome` 可以寫在樣式裡** | `ExWindow`／`WindowBase` 沒扣邊框是高估 16 px；樣式裡的 WindowChrome 沒看到是誤報 | ScreenToGif |
| 55 | **看不見的字寬度是 0** | U+FE0F、200B、200D、FEFF、2060 在 WPF 是 0 寬。⚠ U+FEFF 落在阿拉伯表現形式的範圍裡，要**先**判斷看不見的字 | LayoutOracle `--fallback` |
| 56 | **對照程式的字型假設要跟工具一樣** | 在繁中 Windows 上畫法文、希臘文會用正黑體 UI；工具假設那些語言的 Windows 用 Segoe UI。差距是字型不是版面 —— 比對前用 `defaultFontByCulture` 對齊 | CorpusRender（ScreenToGif） |
| 57 | **行內的 Run** | LineBreak 不算「同一行有別的內容」；元素間的換行縮排是一個空格、用 TextBlock 的字型；LineBreak 兩側的空白被修掉（`--inlines`）。第一版只要有兄弟就放棄，QuillNest 32 處量不到 | QuillNest |
| 58 | **DataGrid 欄標題的字型不是欄的** | 欄的 FontSize／FontWeight 只給儲存格；標題吃標題樣式或 DataGrid 的（`--header-font`） | LayoutOracle |
| 59 | **DataGridColumnHeader 的 Padding** | 全 0 時範本自己用 5,0,5,0（表裡的 10）；否則取代它；BorderThickness 不影響寬度。13 種樣式逐一實測，第一版「加上去」的模型錯了 | LayoutOracle |
| 60 | **報告輸出要 UTF-8** | .NET 被導向時用系統字碼頁；繁中 Windows 是 Big5，實跑 QuillNest 每句中文都是亂碼 | 自家 App 實際使用 |
| 61 | **CorpusRender 的下拉選單** | 可編輯的看 TextBox 的捲動範圍（字元位置與視埠直接相減固定差 2 px）；放畫面元素的選項，框裡是 VisualBrush，下拉清單沒打開過就沒排版、寬度 0 | CorpusRender（ScreenToGif） |
| 62 | **CorpusRender 量換行文字：中日韓每個字都是斷行點** | 用空格切「最長的字」會把一整句中文當成一個字，換行後明明全部顯示也報成被切掉 | 修 QuillNest 之後實測 |
| 63 | **ItemTemplate 畫的是範本，不是項目** | 項目不是容器（ComboBoxItem…）而清單有 ItemTemplate 時，畫面上的字是範本的（ScreenToGif 範本 FontSize=14、項目 12）。照項目量是 21 筆誤報 | CorpusRender（ScreenToGif 編輯器） |
| 64 | **兩個子指令共用一份旗標解析** | `check --sites` 照收、什麼都沒寫，對照腳本讀到一份 20:05 的舊檔案、整個編輯器的比對被默默略過。各自拒絕對方的旗標 | 對照數字不動才發現 |
| 65 | **`UseLayoutRounding` 讓 Auto 欄少一個裝置像素** | ScreenToGif 編輯器的 Expander 標題，旁邊空 200 px，WPF 畫出來仍比文字短 0.5～1.2 px。跟譯文長度無關，工具不模擬；對照報告裡單獨列出，不調容差 | CorpusRender |
| 66 | **收起面板的展開寬度在動畫裡** | Width="0" ＋ 同檔 Storyboard 的 DoubleAnimation To。取最小的非 0 字面值；To 不是字面就不知道。CorpusRender 也要照動畫打開它 —— ⚠ `(Grid.Width)` 的 PropertyPath.Path 是 `(0)`，屬性在 PathParameters | ScreenToGif 編輯器 |
| 67 | **第三方 Grid 子類別不內建** | GridEx 的語意照 Playnite 原始碼寫，但只認設定檔宣告的 —— 別的專案同名類別可能完全不同 | Playnite |
| 68 | **只換範本的 ScrollBar 寬度仍是系統寬** | WPF 預設樣式設了 Width 與 MinWidth；專案樣式只換 Template 時，範本根元素寫多寬都沒用（`--scrollbar`）。OverridesDefaultStyle="True" 才由範本決定 | LayoutOracle |
| 69 | **複製出來的範本要接回原本的資源範圍** | 算範本內距時把範本複製到新文件，複本裡只看得到全域樣式 —— Grid／視窗自己資源裡的捲軸樣式被漏掉，多算 6.5 px。用 LexicalContinuation 從控制項的位置往上找；快取鍵要含資源範圍 | LayoutOracle |
| 70 | **CorpusRender 拿掉 GridEx 的子元素會讓後面的全部錯格** | 自動排列依順序填格。換成空的佔位元素；換命名空間時要宣告前綴，不然預設命名空間被改掉、DockPanel.Dock 解析不到 | CorpusRender（Playnite） |
| 71 | **算範本內距時，內容路徑上的樣式也會設字型** | Playnite 的 TabItem 範本把標題放在 `TextBlock Style="{DynamicResource BaseTextBlockStyle}"` 裡。文字是用控制項的字型量的，所以樣式設的值要跟控制項的一樣（同一個資源也算），不一樣就不知道 | Playnite |
| 72 | **水平 StackPanel 裡太長的控制項保持原寬、被外層裁掉** | 它右邊的 Padding、邊框、Margin 在裁切線外，不會擋到文字（LayoutOracle「trailing:」：WPF 184、工具原本 133）。DockPanel／Grid／Border 會把內容縮窄，右邊照算。只在 check 原諒，而且只原諒讀得出來、確定在右邊的那幾段 | LayoutOracle、CorpusRender（Playnite 保加利亞文） |
| 73 | **跨到星號欄的子元素不會撐大 Auto 欄** | 就算 Grid 放在水平 StackPanel 或外層 Auto 欄裡也一樣；只跨 Auto／固定欄的才會（維持不知道） | LayoutOracle「spanning sibling」 |
| 74 | **側邊的 TabPanel 不算標籤的 Margin** | GetDesiredSizeWithoutMargin：負的不讓標籤列變窄、正的也不讓它變寬。預設範本：最寬的「標題 + 左右 Padding」+ 2，BorderThickness 與選取都不影響 | LayoutOracle「default tabs」 |
| 75 | **對照程式與測試要跟掃描器一樣保留空白** | XDocument.Parse 預設丟掉只有空白的文字節點，Run 之間的空格就不見了 —— 對照程式看起來高估 2.99 px，其實是對照程式自己讀錯 | LayoutOracle |
| 76 | **沒翻譯的字串要在那個語言的版面裡判** | WPF 顯示來源語言的字，但旁邊的譯文比較寬、預設字型也可能不同。ScreenToGif 義大利文：英文選項只剩 101.6 px（英文版面 122.4），先前只判來源語言一次 → 12 筆漏報 | CorpusRender |
| 77 | **UseLayoutRounding 的差距不是「裝不下」** | 每一層捨入到裝置像素，內容大小的文字少畫 0.5～1.2 px；英文在同一位置也少 0.4 px，跟字串長短無關。對照時另外算（drive.js 的 rounding），工具不報 | CorpusRender（ScreenToGif） |
| 78 | **CorpusRender 的「被裁」要看字形** | 字幅比字形寬：只裁到最後一個字右邊的空白時字其實完整（標成 2）。用 FormattedText.BuildGeometry 的右緣判斷 | CorpusRender |
| 79 | **綁定的 Visibility 當成看得見** | 鄰居的寬度一律是被扣掉的（Auto 欄、同一排、標籤列），取大的只會少給文字空間。Canvas 沒寫 Width 時寬度 0（不量子元素） | LayoutOracle |
| 80 | **DataGrid 的星號欄寬是延後算的** | 排進 Dispatcher：只呼叫 UpdateLayout 量到的是 MinWidth（每一案都是 70）。LayoutOracle／CorpusRender 要先讓 Dispatcher 跑完（ContextIdle）再量 | LayoutOracle「star column」 |
| 81 | **依儲存格內容長的欄不能拿 MaxWidth 當寬度** | 那是「資料夠長時」的最壞情況；拿來算星號欄，QuillNest 的來源語言冒出 1 筆只有資料夠長才會發生的溢出。維持不知道 | 語料重跑 |
| 82 | **WPF 套的是 GPOS 的 'kern'，不是舊的 kern 表** | 預設開著（`Typography.Kerning`）。Segoe UI 100 px 的「To」窄 9.8 px。不套時字距多的字串偏寬到 5.7% | WpfOracle |
| 83 | **右到左文字裡，中性字旁邊的字距 WPF 不套** | 空白、標點跟隔壁的字可能分在不同方向的段落：阿拉伯文句子裡「URL 」的「L 空白」(Arial −76) 沒套。這種位置只套會變寬的字距 | WpfOracle --scripts |
| 84 | **阿拉伯文的字距在形狀換過的字形上** | Segoe UI 的阿拉伯文字距掛在 GPOS（arab）、對象是字首／字中形，以碼位查的字距表看不到 → 偏窄 2.8%。匯出時要把 GSUB 跑完再跑 GPOS | WpfOracle --scripts |
| 85 | **形狀的寬度要用「整串總寬 − 延長線」算，不能照字形歸屬分** | Segoe UI 的 ۓ 在字尾時會換掉**前一個**字的字形，寬度落到別的字頭上 → 少 6 px | WpfOracle --scripts（逐字母） |
| 86 | **元素語言是阿拉伯文時，0–9 會換成阿拉伯—印度數字** | 連純數字的字串也換；前面最近的字母是拉丁字母的不換（「8x8」只換第一個）。Tahoma 的比較寬（1171 vs 1118）、Segoe UI 的比較窄 → 兩種都量取寬的 | WpfOracle --scripts |
| 87 | **阿拉伯文的附加符號寬度是 0** | Tahoma 的 U+0654 在 hmtx 有寬度，WPF 量出來是 0 | WpfOracle --scripts |
| 89 | **佈景樣式的 TargetType 常是基底型別** | MahApps.Styles.Button 是 ButtonBase：只比對 TargetType == 控制項會漏掉主要的樣式。量在第一個適用的具體控制項上，記下量在哪個，只套在同一種控制項 | ThemeChrome |
| 90 | **量佈景樣式設了什麼要看值的來源** | 沒設的屬性量到的是這台機器的系統字型（Microsoft JhengHei UI）；MaterialDesign 的 PasswordBox 甚至把 FontFamily 設成系統字型。只記 BaseValueSource 是 Style 的，而且等於系統字型的不記 | ThemeChrome |
| 91 | **捲軸要放進真的視窗才量得到寬度** | 單獨 Measure 一個 ScrollBar 得到 0。MahApps 的捲軸 14（固定）、MaterialDesign 的等於系統寬（跟著縮放 → 用 17.5 上限） | ThemeChrome |
| 92 | **同一個範圍裡有沒量過的佈景，量過的也不能用** | 不知道另一個佈景改了哪些控制項。NETworkManager 的 Dragablz 其實是 git submodule —— 抓下來之後它是專案自己的 XAML（只有 keyed 樣式與它自己的控制項），佈景就只剩 MahApps | 語料（NETworkManager） |
| 93 | **Display 模式的字寬是 hinting 寬度，像素大小 0.5 進位** | 字距也四捨五入到整數像素，**剛好一半往大的進**（Calibri 32 px 的 −1.5 → −1；原本偶數進位拼窄 1 px）。剛好落在半個像素（12.5、31.5 px）時 WPF 字寬用小的或大的、字距可能照另一個算：兩個像素大小都量，字距取三者（兩個整數與原本的大小）最寬 | WpfOracle --display-check |
| 106 | **GDI 的 hinting 寬度就是 WPF Display 模式的寬度** | `fonts export --hinted` 用 GetCharWidth32W 補 hdmx 沒列的 8～48 px（WpfOracle --display-gdi：不含字距時一樣）。GDI 找不到要的字面會**默默換一支**：一定要比 GetTextFaceW、tmWeight、tmItalic，不對就不寫。同名字型不能同時註冊（會選到別支檔案），所以這段不平行。GDI 回報的是系統語言的名稱（繁中 Windows：「微軟正黑體」、Light 是「微軟正黑體 Light」），要用別名比對；Segoe UI Variable 的預設實例 GDI 叫不到名字（選到新細明體），不寫 | WpfOracle --display-gdi |
| 94 | **hinting 旗標說「不改寬度」不能信** | Yu Gothic UI 的 head.flags 第 4 位是 0，照樣在 20、21、24、28 px 改寬度（偏窄 2%）。Consolas 剛好沒改。沒有 hdmx 的大小一律量不到；hinting 讓一個字多出好幾個像素也有（hdmx 實查），沒有上限可估 | WpfOracle --display |
| 95 | **TTC 的字面要照 nameID 1 挑** | YuGothR.ttc 裡的是 Yu Gothic 與 Yu Gothic UI Semilight；Yu Gothic UI Regular 在 YuGothM.ttc。比對程式挑錯字面就以為模型錯了 | WpfOracle --display |
| 96 | **馬拉地文的 ल、श 字形不同** | Nirmala UI 的 dev2 有 MAR 語言系統；用預設的語言系統量 ल 窄 4.5%。印度系文字也要依元素語言挑語言系統 | WpfOracle --scripts |
| 97 | **坦米爾文 virama 後面接鼻化符號是不合法的組合** | WPF 畫一個虛線圓圈佔位，寬到 +45%。這種序列量不到 | WpfOracle --scripts |
| 98 | **畫在前面的母音符號要先移到前面再套字距** | 坦米爾文的 ெ ே ை（與兩段式母音的前段）畫在子音前面，字型的字距是照畫出來的順序套的；照字元順序算，叢集偏窄到 3.7% | WpfOracle --scripts |
| 99 | **標點跟著印度系文字併進同一段** | 「ல்:」的冒號被字型撐開 0.08 px：叢集後面接標點時加匯出時量到的最大值 | WpfOracle --scripts |
| 100 | **叢集相加對印度系文字是安全的近似** | 連寫（半形、合字）只會讓整個字變窄：馬拉地文 1,153 個字，叢集相加沒有一個比整個字窄。子音 + virama 後面接子音的改變量取「所有接法裡最少的」 | WpfOracle --indic |
| 101 | **連寫的改變量要依「兩個子音」記，而且只套一串的第一個 virama** | 依第一個子音記「最少改變」會被不連寫的組合拉成 0（馬拉地文平均偏寬 2.1%）；依兩個子音記之後 0.6%。但三個子音（क्र्श）兩組都套時中間的 र 同時算成下加形與 reph，偏窄 30% —— 只套第一個；後面那個叢集自己又是「子音 + virama」也不套 | WpfOracle --scripts（隨機連寫字） |
| 102 | **帶 nukta 的子音不能用不帶 nukta 的連寫值** | 匯出只算「子音 + virama」兩個字；「子音 + nukta + virama」借用會偏窄 1% | WpfOracle --scripts |
| 103 | **單獨的「子音 + virama」要套 haln** | 卡納達文、僧伽羅文字尾的 virama 由 haln 組成；不套偏窄到 36%。僧伽羅文的 virama 一律看得見、跟子音成合字：照全部特性跑 | WpfOracle --scripts |
| 107 | **一個罕用字可以讓整個文字系統都偏寬** | 泰盧固文每個叢集交界都多 185 單位（9%），因為「接任何叢集時最多變寬多少」的最大值全來自已廢用的 ఴ（它的 virama 形往左伸）。拿掉後平均偏寬 9.3% → 7.9%。卡納達文的 ೞ 同一類。偏寬查原因：先看最大值是哪一個字造成的 | 匯出時印 argmax |
| 108 | **這支匯出引擎不是真的排版引擎** | 不處理特性遮罩、不做 reph／前置母音的最終重排：高棉文「ត៉ា」窄 0.44 px → 有沒有聲調轉換符號都算、取寬的；reph 前後都算；前置母音在 virama 看得見時只移到後一個子音前面。每加一種文字都要先用 WpfOracle --scripts 對照，**偏窄超過 0.25% 就不開** | WpfOracle --scripts |
| 110 | **LookupFlag 要處理** | 不處理時 Nirmala UI 的奧里亞文「ଦ + 下加形 ଭ」被一個該跳過下加形（附加符號分類 8）的 lookup 連成寬合字，連寫全部沒變窄（平均偏寬 5%）；緬甸文 ဋို့ 窄 29%。處理之後要注意：巢狀 lookup 在最後一個比對位置插入字符時，下一個位置要照整體增減算，否則同一條規則重套到記憶體用光（OutOfMemory，匯出整支字型讀不了） | WpfOracle --scripts |
| 111 | **「最少變窄」會被一個例外拖到 0** | 奧里亞文 1,444 組連寫裡 1,380 組被「後一個子音接 virama」（量的時候本來就不套）或 nukta、ୁ 形式拖成 0。量的時候不套的形式匯出也不要算；比單獨子音變窄得少的母音符號另外記 | 匯出時印每一組的值 |
| 112 | **調規則用的字串不能拿來驗收** | 用種子 31 的字串調完全部通過，換種子 777 冒出古木基文 −8%、奧里亞文 −5.9%、卡納達文 −1.9%（而且已經發佈的版本就有）。WpfOracle --indic-gen 用 `XF_GEN_SEED`、gen-sea.js 第二個參數換一組 | WpfOracle --scripts |
| 113 | **印度系文字要窮舉才算驗收** | 兩組隨機字串都過了，窮舉「每個連寫 × 每個母音符號／nukta／鼻化符號、每個不帶符號的三子音連寫、再抽 2 萬個帶符號的」（十種文字約 240 萬句）還冒出**上一版就有**的少算：孟加拉文 হ্যৃ −17%、奧里亞文 ଧ୍ଯି −35%、卡納達文 ಜ್ಞು −19%、馬拉雅拉姆文 യ്യൢ −32%。`XF_GEN_EXHAUSTIVE=1 WpfOracle --indic-gen`（高棉文也有） | WpfOracle --scripts |
| 114 | **匯出引擎不做 WPF 的音節重排** | 下加、後加的母音符號 WPF 放在主子音旁邊（হ্যৃ 的 ৃ 跟 হ 成合字；ಜ್ಞು 不成 ಜ್ಞ 合字）；前置形（泰盧固文、馬拉雅拉姆文的 ra）畫在最前面，**而且是搬過去之後才套最後一階段的規則**（గ్రై 的 ra 換成寬的那個字形）；奧里亞文的 ଁ 掛到第一個子音上。匯出時這幾種排法都算、取寬的，只對真的會變成下加／後加／前置形的子音做（每個子音都做的話，窮舉的平均偏寬馬拉地文 10% → 27%）。`XAMLFIT_INDIC_TRACE="碼位,…;…"` 印引擎排出的字形，`WpfOracle --glyphs` 印 WPF 的 | WpfOracle --glyphs |
| 115 | **三個子音的連寫依後兩個子音記** | 只記一個總最大值時，卡納達文、泰盧固文三子音的字平均偏寬 40～60%（下加形都被當成全寬）。中間是 ra、ya（有 reph、後加形）時引擎在連寫中間也照樣套，算出來偏窄 16～34%：這些用同類裡的最大值。後兩個都是下加形時母音符號掛在第一個子音上跟它成合字，帶符號的要每個第一子音都試。最後一個子音帶 nukta 時 WPF 整串不連寫（奧里亞文 ନ୍ଫ୍ଯ଼），另外記 | WpfOracle --scripts（窮舉） |
| 116 | **高棉文的 robat 只能緊接主子音、coeng ro 一串只能一個** | robat 接在下標子音或母音後面、兩個 ្រ：WPF 畫虛線圓圈（寬到 3 倍）。窮舉時六萬多個「少算」全是這個 —— 先確認是不是虛線圓圈再查量法 | WpfOracle --glyphs |
| 117 | **蒙古文的寬度要分很細，合字要整對記** | 每個字各取最大值時平均偏寬 60%：擴充字母（托忒、錫伯、滿文）混進一般字母、陰陽性、FVS、MVS／窄不換行空白前後、在不在第一個音節、前一個是不是母音，都會換字形；子音 + 母音的合字 WPF 整個算給子音、母音分到 0，要整對一起查。FVS 要沿用前一個字母的形狀特性（跟 HarfBuzz 一樣），不然引擎沒把它換成零寬字形（2214 單位）。MVS 在字中間 WPF 畫 205 單位寬，不是看不見的字 | WpfOracle --scripts、--mong-attr |
| 118 | **WPF 不認得「Segoe UI Variable」** | 它把名字拆成「Segoe UI」+ 字面名稱「Variable」，畫的是 Segoe UI（「Segoe UI Foo」也一樣）。可變字型 WPF 認得的家族是「家族名 + 那組實例共同的字」：Segoe UI Variable Text／Small／Display，字重是各具名實例。寬度要讀 HVAR，字距要讀 GDEF 的變化量 —— PairPos 格式 1 的裝置表**從 PairSet 起算**，不是從子表；不讀時粗體偏窄 0.16% | WpfOracle（`XF_TEXT_FACES`） |
| 119 | **可變字型的 Display 寬度是線性寬度四捨五入，不是 GDI 的** | Segoe UI Variable Small 10 px 的 i：WPF 3 px、GDI 2 px。WPF 不對可變字型 hinting：15 個實例 × 34 個字 × 8～24 px 逐字量（`WpfOracle --char-display`），除了小數點後 .49x 的（WPF 的前進寬度有小數，度量檔是整數），全部等於四捨五入 → 0.485 就進位。字距 WPF 怎麼進位找不到規則（四捨五入在 2,025 句裡窄 75 句）：往零取整。⚠ 上一輪寫「也不是四捨五入」是錯的：那次拿 GDI 的寬度去比，GDI 自己把幾個字捨掉了 | WpfOracle --char-display、--display-check |
| 120 | **完整的度量檔 gzip 後只剩五分之一** | 37 個家族加緬甸、藏、蒙古文字型 38 MB 的 JSON 壓成約 6 MB：`fonts export` 預設就寫 `xamlfit.fonts.json.gz`，讀的時候看檔頭（1F 8B）自動解壓；同一個資料夾兩個名字都有時用比較新的 | — |
| 121 | **三子音連寫的多算幾乎都來自「不分母音符號」** | 卡納達、泰盧固、奧里亞文的多算 90% 以上在三子音的字（平均偏寬 35～46%），兩子音只有 1～7%。照 WPF 規則只排一種順序（找主子音、符號緊接主子音）平均多算一點都沒降、還冒出偏窄 —— 「幾種排法取寬的」不是原因。依最後一個子音帶的符號分開記之後：卡納達 4.5～5% → 2.7～2.9%、泰盧固 3.7% → 1.7～1.8%、奧里亞 3.7～4.3% → 1.6～2.0%。代價：Nirmala UI 的度量約 7 → 12 MB | WpfOracle --scripts |
| 122 | **附加符號的定位特性也會改寬度** | Nirmala UI 奧里亞文的 `blwm` 有一條上下文定位：兩個下加形疊在一起時前一個撐開 550 單位。匯出只套 kern、dist 時三子音連寫偏窄到 27%（原本被「不分符號的最大值」蓋住）。匯出引擎現在套 kern、dist、abvm、blwm、mark、mkmk（只做會改寬度的單一／成對／上下文定位） | WpfOracle --glyphs、fontTools |
| 123 | **前置形移到主子音前面，不一定是最前面** | 馬拉雅拉姆文 ട്ച്ര：第一個子音的 virama 看得見，音節在那裡斷開，ra 的前置形畫在 ച 前面（−2%） | WpfOracle --glyphs |
| 124 | **高棉文的母音符號改的是第一個子音的寬度** | Leelawadee UI 的 វ្ច្ឌី：ី 讓 វ 寬 150 單位。三子音帶符號時只抽兩個第一子音試會漏（−18%）→ 高棉文（主子音一定是第一個）每個第一子音都試，Leelawadee UI 匯出 30 秒 → 3 分鐘 | WpfOracle --scripts（窮舉） |
| 125 | **WPF 把不是家族的名字拆成「家族 + 字面名稱」** | `Segoe UI Variable` → Segoe UI（`FontWeight=Bold` 就是粗體）、`Times New Roman Italic` → 斜體、`Arial Foo Bar` → Arial。要先知道整個名字不是裝著的字型才能照做：度量檔記匯出機器上的家族名（`installedFamilies`），沒有就不拆 | PowerShell + PresentationCore |
| 126 | **緬甸文 ြ 的單一定位 +440，WPF 不套** | Myanmar Text 的 `dist` 裡有一條最上層的單一定位（type 1）把 ြ（103C）往右推 440 單位，照套的話每個帶 ြ 的字偏寬約 5%。WPF 量到的寬度裡沒有它。整個 `dist` 不套又會讓 ya 下加形偏窄 24%（疊在一起的 ra 那 +350 是上下文定位，WPF 有套）。所以只對 `NoDistOn` 列的字（緬甸文 103C）跳過最上層的單一定位，其他照套 | WpfOracle --scripts（my_cl / my_sea） |
| 127 | **蒙古文的鄰字鍵要有訓練字蓋得到** | 加了第 16–21 位（母音記前一個字母、子音記後一個字母）之後，訓練字裡沒有的組合退回粗鍵：只用陽性／陰性母音產生訓練字時，中性母音 ᠢ 開頭的字偏窄 7.36%、加到 15 萬字還有 −3.04%。訓練字的母音要含中性的 ᠢ，數量加到 40 萬 | node gen-mong.js + WpfOracle --scripts |
| 128 | **緬甸文的叢集邊界不能照下一個叢集的第一個字形記** | 試過依「下一個叢集畫在最前面的字」（ေ、ြ）分開記邊界寬度：產生的字偏窄 12%、真實的緬甸文 −1.99%（前置符號的字距跟後面的子音也有關，一個鍵蓋不住）。已整個拿掉，別再試同一招 | WpfOracle --scripts（my_sea / real） |
| 129 | **WPF 換數字有自己的一張表，不照 .NET 的 DigitSubstitution** | 緬甸文真實句子「…မအောင်မြင်ပါ: {0}」偏窄 0.66%：元素語言是 my 時 WPF 把 0 畫成 ၀（Myanmar Text 寬 17%）。.NET 列為原生數字的 97 個文化逐一給 WPF 量：一律換的只有 my、dz、ne-IN、ks、lrc、mzn、pa-Arab、ps、sd、ur-IN、uz-Arab；ar、fa 只在阿拉伯字母後面換；km、bn、nqo、fa-AF、ne-NP、ur-PK 不換。表在 `TextMeasure.NativeZero`，兩種數字都量取寬的（App 可以用 NumberSubstitution 關掉替換）。這個偏窄之前被緬甸文的多算蓋住 | WpfOracle --glyphs / --scripts（XF_SCRIPT_SET） |
| 130 | **夾在蒙古文裡的標點也套蒙古文的規則** | 蒙古文真實句子裡的「《」偏窄 0.44%：Mongolian Baiti 的 `rclt` 無條件把 60 個標點換成另一個字形（《 1026 → 1116 單位），WPF 只對跟蒙古文排在同一段的標點套（單獨的 《 不套）。匯出時每個標點夾在蒙古文裡排一次，比原本寬的記成 `1,碼位`（25 個）；字串裡有蒙古文就用那個寬度 | WpfOracle --scripts（mn_real2） |
| 131 | **reph 只給音節開頭的 ra** | 匯出引擎原本對每個「ra + virama」都套 rphf，連寫中間的 ra 也變成 reph、算出來比 WPF 窄，所以中間是 ra 的三子音連寫只能用總的最大值（卡納達文這種字偏寬 16～23 px）。改成只有前面沒有子音（或後面沒有子音：reph 移到後面的那種排法）的才套。只定義了 `Ra` 的文字系統這樣遮；沒定義的照舊全部套、中間那個子音也還當特殊的 | WpfOracle --scripts（kn_chain）、窮舉 |
| 132 | **ra 開頭的三子音連寫要另外記，帶符號的多寬量還是要拿 ra 取樣** | 卡納達文每一組（C2, C3）都被 ra 開頭的撐大。分開記之後只從自己這組取「帶符號時多寬多少」的樣本：窮舉抓到孟加拉文 ঘ্দ্বু 偏窄 21%（原本 ra 的多寬量剛好蓋過）、馬拉雅拉姆文帶前置母音的 −7%、奧里亞文 ra 開頭帶鼻化符號的 −0.17%。樣本照舊（全部 C1 裡最寬的兩個與 ra），馬拉雅拉姆文帶前置母音時每個 C1 都試，奧里亞文 ra 開頭帶符號的不比其他 C1 窄。ra 的鍵只記跟一般的不一樣的（奧里亞文 2.6 萬個裡 2.4 萬個一樣） | 窮舉（XF_GEN_EXHAUSTIVE） |
| 133 | **緬甸文交界依符號記，後一個叢集要依上方符號挑** | 交界撐開多少幾乎只看兩邊的符號（1,600 組對照）。改成依符號記時：只有子音的叢集全部共用一個鍵會讓真實文字偏寬 10%（沒有符號時看子音）；後一個叢集只挑「畫出來的第一個字」的最短代表時真實文字偏窄 0.21%（ပေါ် 接 ရိ 撐開 4.69 px，接 ရ 不撐開）。挑法改成「第一個字 + 上方符號」，候選從 40 個變 360 個，單執行緒一支字型要 9 分鐘，改成平行算；完整匯出 20 → 26 分鐘。另外試過再記一份依最後兩個字的、取小的：每一組結果都一樣，拿掉了 | WpfOracle --scripts（my_sea、real、grid） |
| 134 | **連寫的值跟交界的值不能重複算** | 泰盧固、古吉拉特文（叢集會互相影響）每個叢集交界都加「接任何叢集最多撐開多少」，連「హ్」接 ణ 也加（+1576 單位），連寫值（−1877）又算一次：హ్ణ 偏寬 71%。兩個子音的連寫中間不加交界，連寫後面改用依兩個子音記的「接任何一個字最多撐開多少」（`ConjunctTrailKey`；只用後一個叢集自己的交界時 హ్భ + క 偏窄 0.17 px）。三個子音以上照舊加：拿掉的話窮舉偏窄 2.6%（原本被重複算的量蓋住） | 窮舉 + 隨機字 |
| 135 | **三子音連寫扣掉 C1 + C2 的連寫值只能用在不帶符號的** | 第一個子音不同時整串差 5～15 px，扣掉 C1 + C2 的連寫值後 1～4 px。全部形式都這樣記：古木基文 ਝ੍ਯ੍ਝ −5.6%（特殊的中間子音在總最大值 ≤ 0 時沒寫進表）、馬拉地文 −6%、奧里亞文帶 nukta −4.6%（帶符號的多寬量是從幾個 C1 取樣的，扣掉連寫值後蓋不住沒取樣的）。只給最後一個子音不帶符號的另外記一個鍵（`ChainBareKey3`，每個 C1 都試過），再加連寫後面接一個字最多撐開多少（卡納達文 ತ್ಥ್ಯ + ಶ 寬 0.06 px） | 窮舉 + 隨機字 |
| 136 | **「母音符號搬到第一個子音後面」那種排法不能隨便拿掉** | 泰盧固文、奧里亞文照原本的順序排跟 WPF 一樣寬的組合佔九成以上（只差拆成兩段的母音），看起來這種排法是多餘的。只對拆成兩段的母音搬：泰盧固文平均一點沒變，奧里亞文帶 ya 的連寫偏窄到 40%（WPF 真的會搬）。撤掉 | 窮舉 |
| 137 | **緬甸文交界依兩邊記會偏窄** | 真實的緬甸文多算的 0.87 個百分點都在交界（不加交界時平均 0.03%、最窄 −1.99%）。依「前一個叢集的符號 + 後一個叢集的種類（第一個字 + 上方符號）」記：平均降到 0.04%，但每一種後一個叢集只拿最短的一個試，帶 ့、ွ、ှ 的撐得更開，產生的字偏窄 12%。要全部試是 4 萬 × 4 萬，撤掉 | WpfOracle --scripts |
| 138 | **匯出慢在總工作量，不在哪一段單執行緒** | 迴圈改平行沒有變快（Nirmala UI 36 個字面 × 文字系統的工作已經佔滿 20 核）。真正有用的是排版引擎：每個 lookup 先記「可能從哪些字開始」，其他位置直接跳過 —— 輸出逐位元組一樣，Nirmala UI 534 → 316 秒、Myanmar Text 488 → 108 秒。`XAMLFIT_DEBUG=1` 匯出時印每支字型、每段花的時間 | — |
| 139 | **字距要照 WPF 的段與語言套，不能把全部 lookup 取聯集** | 字距原本是所有文字系統、語言系統的 lookup 聯集，依碼位查。三個錯：(1) 跨文字系統：希臘文後面「 API」的空白在希臘文那段、A 在拉丁文那段，WPF 不套（Arial 偏窄 1.3%）；(2) 別的文字系統的 lookup：Calibri 阿拉伯文的 lookup 有「",」（拉丁文偏窄 3.6%）、Tahoma 跟 Ebrima 的拉丁文根本沒掛 kern；(3) 語言：Segoe UI 的 latn/TRK 少了「Ta」「Te」的 lookup（土耳其文偏窄 2.9%），Arial 的土耳其文用 locl 把 i 換成沒有字距的字形（−0.5%）。度量檔記每個 lookup 掛在哪些系統、每個語言換了哪些字；共用字跟著前一個有文字系統的字，只有共用字的一段當拉丁文 | WpfOracle --scripts（XF_SCRIPT_SET 七支字型 × 八種語言） |
| 140 | **WPF 每 100 個字一段排，字距不跨段** | 俄文長句「…процедуру.」偏窄 0.19%：「у.」剛好在第 99、100 個字（UTF-16），WPF 沒套字距；第 199／200 個也一樣。阿拉伯文的連寫、印度系的連寫會跨段（只有 GPOS 字距不跨） | WpfOracle --glyphs |
| 141 | **組合符號：WPF 畫寬度 0，有合成字就組起來** | 分解寫法的越南文偏窄到 6%、偏寬到 64%：Segoe UI 的 U+0323 在 hmtx 寫 682、WPF 畫 0；「T + e + ̂」WPF 畫成 T + ê（字距是 T–ê 的）。照原樣量（符號 0、後面接符號的字跟前一個的字距只套會變寬的）與 NFC 各量一次取寬的；字型沒有那個符號 WPF 畫缺字方框（Verdana 的 U+031B 1 em）→ 量不到。globalization-invariant 模式不能正規化（PlatformNotSupportedException），只照原樣量 | WpfOracle --glyphs / --scripts |
| 142 | **Nastaliq 的判斷是推的，不是量的** | 匯出引擎不做草寫連接（GPOS 'curs'）。這台機器沒有 Nastaliq 字型（Urdu Typesetting 是 Windows 的選用功能）。有 'curs' 的 Dubai 不理它量出來 0.03% 以內（Light 有一半以上錨點不在邊上也是）—— 所以只對「草寫連接至少 100 個字、大多數錨點不在邊上」的字型不匯出阿拉伯文。拿到 Nastaliq 字型要先對照 | WpfOracle --scripts（XF_SCRIPT_FONTS=Dubai） |
| 143 | **希伯來文的點也會換掉前面的字** | Arial 的「ע + ִ」WPF 畫成另一個 ע（1096，原本 1084 單位）：ccmp 換的。匯出時每個字母接每種符號跑一次 ccmp，取最寬的換過的字形（`markedWidths`，希伯來文的點與拉丁、希臘、西里爾的組合符號）；量的時候後面接符號的字用它。取各種符號裡最寬的，帶點的希伯來文偏寬約 0.5% | WpfOracle --scripts（he 帶點） |
| 144 | **阿拉伯字母跨字型連寫量不到** | 拿 Dubai 量隨機的阿拉伯字：度量檔裡有別的字型時，Dubai 沒有的字母（ؿ）由後備字型補，照連寫的形狀量偏窄 41%。WPF 每支字型各排一段，兩邊不連。跟前一個字母連寫、但是別支字型畫的 → 量不到（只有 Dubai 一支的度量檔時這些字母本來就缺字，看不出來） | WpfOracle --scripts（XF_SCRIPT_FONTS=Dubai，完整度量檔） |
| 109 | **產生測試字串時順序寫錯，WPF 會畫虛線圓圈** | 緬甸文「်」寫在「့」前面、寮文聲調寫在 ະ 後面：WPF 畫虛線圓圈（寬很多），看起來像工具偏窄 18%。先確認字串本身合法；工具這邊對不合法的順序報量不到（InvalidPairs） | WpfOracle --scripts |
| 104 | **古吉拉特文、泰盧固文的叢集會互相影響** | WPF 套字距時**跳過**附加符號：「દૃં」+「ડ」照「દૃ」+「ડ」撐開；這支匯出引擎不處理 LookupFlag，量不到。改成每個交界加「這個叢集或它任何前綴接任何叢集時最多變寬多少」；泰盧固文另外不用連寫值（ళ్కి 偏窄 2.8%）（偏寬 1.9%／7.9%，偏窄 ≤0.03%） | WpfOracle --scripts |
| 105 | **佈景的範本裡可能有 UseLayoutRounding** | 控制項本身沒設，範本裡的元素設了：內容寬度帶小數時控制項寬度被捨入到像素（HandyControl、WPF-UI 幾乎每個控制項）。用小數寬度的內容在真的視窗裡量才看得出來；當鄰居時多留 1 DIP | LayoutOracle --theme |
| 88 | **成對的表蓋不住跨三個字以上的上下文規則** | Segoe UI 的 ے 依前面兩個字換長度（另存三字改變量）；Segoe UI 的點避讓字距、Calibri 6.27 的大量 calt 跨更遠。匯出時用 2 萬個隨機字自我檢查，拼窄的字母移出驗證清單（Segoe UI 13 個少用字母），剩不到一半整支不寫（Calibri） | 匯出自我檢查 |
| 145 | **元素自己有 Width／MaxWidth 時，水平 StackPanel／Auto 欄裡的 Wrap 照樣換行** | WPF 的 MeasureCore 先把可用寬度夾到元素自己的 Width／MaxWidth，父層給無限寬也一樣；「換行失效」只在元素與那個容器之間一層都沒有上界時成立。第一版把 ZeroCel 唯二的 fail 報在 `TextBlock Width="120" TextWrapping="Wrap"` 上（溢出 72 px），實際折成兩行。連帶：換行寬度是**第一個確定的上界**（自己的 Width、固定欄），看得見的寬度是全部上界取小 —— `Width="300"` 放在 100 的欄裡照 300 換行、每行被裁掉 200，之前報成無害的 reflow（`AvailableWidth.WrapPx`、LayoutOracle `--wrap`） | 回報 1（ZeroCel） |
| 146 | **UserControl 裝在哪個視窗裡，XAML 看得到** | 根元素的 x:Class 對得上放它的 `<views:CanvasView/>`（clr-namespace）。第一版只看「所有視窗的共識」，主視窗沒設字型、對話框設 Segoe UI 就把只放在主視窗裡的三個 UserControl 100 處全擋掉。現在順著放置關係找到視窗；放在不一致的視窗、資源字典、循環 → 仍不知道，原因點名檔案；沒有 XAML 放它才退回共識 | 回報 2 §2（ZeroCel） |
| 147 | **對照程式量換行要用 DesiredSize.Height，不能用 ActualHeight** | 直接放在視窗裡的 TextBlock 被拉高到整個視窗（300 → 「20 行」）；DesiredSize 才是文字自己的高度。另外有 MaxWidth 的元素換行之後會縮到最寬的那一行（117.5 不是 120），那不是裁切，寬度比對的案例要用不換行的文字 | LayoutOracle `--wrap` |
| 148 | **UserControl 的寬度也順著放置關係走** | ZeroCel 351 處「到根都沒有上界」全在 UserControl 裡：走到根就停，而放它的主視窗寫了 Width=1280。走到根時從放它的元素（`WidthResolver.PlacementsOf`，照 x:Class 對 `<views:Name/>`）用 `OuterWidth` 接著往上，取最窄的；有一個放它的地方算不出來就量不到（它可能更窄）；全部查不到上界才是查不到上界。根元素的 Margin 在自己這邊扣，放它的元素的 Margin 在那邊扣 | 回報 2 §3-2（ZeroCel） |
| 149 | **視窗的 Width 是初始大小，能縮的視窗可以縮到 MinWidth** | 工具一向拿 Width 當上界（偏樂觀）。`assumeWindowMinWidth` 開了才改用 MinWidth（字面值、視窗能縮、MinWidth < Width），報告標明是宣告的最壞情況。LayoutOracle「minwidth:」案例把視窗縮到 MinWidth 再量：三案 0 高估 | 回報 2 §3-2 |
| 150 | **快顯的內距要真的打開才量得到** | ContextMenu 13（Padding 4 + Border 2 + 範本其他 7）、ToolTip 14、子選單的 Popup 6、裸 Popup 0；MenuItem 子項 85 跟表一致。ChromeGen 離線 Measure 量不到快顯（坑 61）；`LayoutOracle --popups` 放進真的視窗、IsOpen 再量，兩個內容寬度斜率都是 1。這幾個條目只在使用者宣告 `popupMaxWidth` 時用到，不宣告快顯照舊不檢查 | LayoutOracle `--popups` |
| 151 | **PR 留言截斷要截在整行上** | `head -c 60000` 會把一行切在 code span 中間：收尾的反引號沒了，被切開的那段裡的 `[文字](網址)`、`@帳號` 在留言裡生效（也可能切在 UTF-8 字中間）。每一行都自己關好 code span，所以 `head -c 60000 | sed '$d'` 丟掉最後那半行。XamlContrast 1.8.1 的 action.yml 有同一段 | 提交後的自動安全審查 |
| 152 | **翻譯完整度只讓會當掉的那一種擋 build** | 漏翻（warn）與寫死的字（info）一升級就會在每個有譯文的專案冒出來；拿它們擋預設的 gate 等於「永遠開火的閘門」。只有 `placeholder-mismatch` 的 fail（譯文的編號超過來源、或大括號不成對 → String.Format 丟例外）擋。看的是整份字串表（程式碼用的字串也是翻譯對象），不是只看 XAML 引用的鍵。來源語言不是組合格式字串（`{name}` 這種）就不比 —— 不知道它怎麼被用 | 設計決定（0.5.0） |
| 153 | **度量檔不該說出匯出那台機器裝了什麼；Segoe UI Variable 不預設匯出** | `installedFamilies` 原本記整台機器的全部家族，只是為了拆「Segoe UI Variable」這種名字。拆名字只需要匯出的家族與「名稱以它們開頭」的家族（`MetricsFile.RelevantInstalledFamilies`；測試比過兩份清單對每個名字的答案一樣）。Segoe UI Variable 依 Microsoft 字型 FAQ 不授權在 Microsoft 產品之外使用：不帶 `--family` 時跳過並說明。CI 現場產生：GitHub 的 windows-2022／2025 字型齊全、寬度跟桌機一樣，只有 Segoe UI 收的字略少（2022 最少）。授權沒有答案，法務筆記在 `docs/歸檔/`（不進 git） | 設計決定（0.6.0）、探測分支實跑 |
| 154 | **快顯的字型不從擁有者繼承** | WPF 實測（視窗 Courier New 30）：Button 的 ToolTip、ContextMenu、裡面的 MenuItem 都是系統字型 12（ToolTip／ContextMenu 的預設樣式用 SystemFonts 設了字型，樣式贏過繼承）。之前 `<Button.ToolTip><TextBlock/>` 繼承了視窗字型 —— 有宣告 popupMaxWidth 的專案會量錯。StyleIndex.ResolveEx 走到 `<X.ToolTip>`／`<X.ContextMenu>` 就停（只停 Font*）；字串 ToolTip 的寬 = 文字 + 14（`LayoutOracle --popups`） | PowerShell + PresentationFramework、LayoutOracle --popups |
| 155 | **浮水印不畫在打字的那塊區域** | `LayoutOracle --watermark`：MahApps 2.4 外框 − 10（打字區 − 14，明寫 Padding 不影響浮水印）、MaterialDesign 5.3 外框 − 明寫 Padding（打字區 − 2）、WPF-UI 4.3 ui:TextBox 外框 − 21.6；HandyControl 3.5 的一般 TextBox 根本不畫 InfoElement.Placeholder。拿佈景量到的 TextBox chrome 去算浮水印是錯的。量過的組合以外一律量不到 | LayoutOracle --watermark |
| 156 | **清單範本的捲軸不在範本裡算** | ListBox／ListView 範本的 ScrollViewer 跟著清單的 ScrollViewer.*（WPF 把它綁到範本的父層）。TemplateChrome 把複本的捲軸關掉只量內距，捲軸與水平捲動留給 Step 的 ScrollingLists（跟預設範本同一套）；範本的 ScrollViewer 自己寫死捲軸 → 不知道（LayoutOracle「ScrollViewer sets its own H=Auto」WPF 185、清單說 Disabled） | LayoutOracle「ListBox template…」 |
| 157 | **專案改不了的「量不到」不能進可解析率的分母** | 視窗標題第一版用 Unmeasurable：Cornea 100% → 95.2%、QuillNest −1.9 點，而專案沒有任何辦法讓它量得到 —— 就是永遠開火的閘門。改成新的 WidthStatus.DrawnByWindows，跟 InTemplate 一樣單獨列、不進分母 | 五個專案實跑 |
| 158 | **路線圖上的規則也要先有語料證明它卡住了** | 「照 MergedDictionaries 走合併圖」排在 0.x 第 4 項；實查五個專案（含 ScreenToGif、Playnite）0 個位置卡在定義矛盾，而 Playnite 在執行期從資料夾載入佈景字典。沒做，理由寫進 ROADMAP | budget CSV 全文搜尋 |
| 159 | **Expander 左右展開時標題不轉向** | 直覺以為標題轉 90 度、旁邊那欄只有一行字高；WPF 實測那一欄 = max(標題寬, 箭頭 19) + 2 + 左右 Padding，內容區再扣一次 Padding（ToggleButton 與 ExpandSite 都綁 Padding）。字級 12／20 兩組量出來的「欄寬 − 字寬」都是 2，用來確認常數 | LayoutOracle「Expander Right／Left content…」 |
| 160 | **路線圖寫的卡點要先重現** | 「標題在巢狀 ToggleButton 裡算不出來」寫進 ROADMAP 時是對的，0.8.0 加案例時已經全部一致（後來的 TemplateChrome 早就處理了）；真正還卡著的是左右展開。先加案例看工具現在怎麼答，再決定要修什麼 | LayoutOracle |
| 161 | **標題列的 DIP 尺寸跟著縮放變** | 125% 時標題列按鈕一顆 49.3 DIP，不是名義上的 46。只在一種縮放量出來的模型拿去其他縮放可能高估，所以標題維持 drawn-by-windows。改縮放是系統設定，不要為了量測去改；要在不同縮放的機器上各量一次 | titlebar 量測（PrintWindow 比對） |
| 162 | **Windows 11 的標題不是用系統的標題字型、也不是 GDI 畫的** | WPF 的 SystemFonts.CaptionFontFamily 在繁中 Windows 回報 Microsoft JhengHei UI，標題實際是 Segoe UI（「Save Document As」正黑體 104.2、Segoe UI 97.9、畫出 99.2）。GDI 的 hinting 寬度又寬 7～9 DIP。22 句畫出來的字跟 Segoe UI 12 的線性寬度差在 1 DIP 以內 | prototype/TitleBar |
| 163 | **量標題列可用寬度用刪節號停的地方** | 一長串 l 的刪節號停在真正右緣前 1.6～4 DIP，當下界剛好保守。四種縮放的損失 100% 最大（194／192／192／190.9）；按鈕 146～148 DIP，不是名義上的 46×3。改縮放是使用者的事：請他切，一種縮放跑一次 titlebar.ps1。⚠ 量到一半縮放被切回去，GetDpiForWindow 會照實回報 —— 看輸出第一行的 scale，不要照自己以為的縮放記 | prototype/TitleBar |
| 164 | **探針用的副本不能留在語料裡** | 為了讓 CorpusRender 畫 UserControl，把 ResizePanel 內嵌進 Editor 的副本放在語料目錄，下一次掃描就多出 5 筆重複的 finding。副本用完就刪，或放在語料外面 | ScreenToGif 實跑 |
| 165 | **有名字、沒寫字的文字元素是程式填的** | ZeroCel 分割檢視右邊停靠的 `TextBlock x:Name="ZoomText"`，程式填「25%」。當成空字串量 0 寬 → 旁邊的按鈕多 28 px，「實際大小」實機被切、工具說裝得下。現在寬度不知道（`ElementMeasurer.FilledByCode`）；沒名字的空元素照舊是空的 | 回報 3 §1 |
| 166 | **鄰居量不到時保留上界，不要整個放棄** | 只扣它確定的 Margin＋MinWidth，結果放在 `AvailableWidth.UpperBoundPx`、狀態照舊是卡住（可解析率不變）。check 連上界都放不下就報（「鏡像檢視」整顆在視窗外），放得下列成沒判 —— 不准說沒問題。副作用：原本被第一個擋路者蓋掉的「在範本裡」現在走得到 | 回報 3 §1 |
| 167 | **條件相反的 Visibility 不會同時出現** | ZeroCel 批次匯出的「跟隨各 .zcel 內設定」（InverseBoolToVis）與「輸入框 + 1–60」（BoolToVis）綁同一個 UseOverrideFps：照坑 79 兩個都扣，多扣了被藏起來那一個的寬度、報出假的溢出。轉換器的意思靜態看不出來 → 設定檔 `visibilityConverters` 宣告；WPF 內建的 BooleanToVisibilityConverter 認得。ConverterParameter、不同來源、自己有 DataContext 的不算。budget 整排扣的時候也一樣：綁同一個屬性的鄰居分成「true 時出現」與「false 時出現」兩組，只扣寬的那組（0.10.1；複驗時那排第一顆 CheckBox 還是兩組都扣，可用 11.0） | 回報 3 §2、§5 |
| 168 | **照回報的文字重建重現不出來時，要原始 XAML** | 回報 3 第一次照描述重建，兩處都重現不出來（描述沒提「沒寫 Text 的 TextBlock」與「綁同一個屬性的兩個 Visibility」）；拿到原樣摘錄後兩處都準確重現。回報描述的是使用者看到的樣子，不是工具看到的結構 | 回報 3 |
| 169 | **控制項的字串內容由 ContentTemplate 畫的時候，字是範本畫的** | ZeroCel 的共用樣板 `<DataTemplate><TextBlock Text="{Binding}" TextWrapping="Wrap"/>` 讓按鈕折成兩行，工具沒讀 ContentTemplate、照一行量 → 23 筆誤報。換行寬度就是控制項的內容區（跟 ContentPresenter 自己的 TextBlock 一樣），水平 StackPanel 裡沒寬度的照樣不換行（LayoutOracle `--wrap`「template:」7 案）。只認「整個範本就是一個 TextBlock、Text 是 {Binding}」，其他範本（圖示、自己的字型或 Margin、綁別的屬性、Selector、同名好幾份、隱含 TextBlock 樣式改了字型）一律量不到 —— 以前照「沒有範本」量，錯在看起來裝得下那一邊。DataTemplate 資源在 StyleIndex 裡解析成帶編號的記號（`DataTemplateOf` 換回元素），樣式鏈、同檔優先不用重寫 | 回報 4 |
| 170 | **範本裡的 TextBlock 只吃 App 層級的隱含樣式** | 0.11.0 只要有樣式設了字型就擋：ZeroCel App.xaml 的全域 TextBlock 樣式寫死 FontFamily，32 處從量到變成擋住。LayoutOracle `--wrap`：視窗、Grid 自己 Resources 裡的 FontSize=20 不會套進 DataTemplate（範本邊界）、App 層級的會（`Application.Current.Resources`，WPF 折成 5 行）。寫死的值照它量，讀不出來才擋（`StyleIndex.ApplicationImplicitSetter`、`FontSpec.Read` 的 drawnBy）。對照程式的「APP:」案例把樣式放進 Application.Resources、工具那邊寫 App.xaml | 回報 4 §4、LayoutOracle |
| 171 | **依型別的 DataTemplate 畫在唯一能畫它的 ContentControl 裡** | ZeroCel 工作室版五個頁面都是 Window.Resources 裡 `DataTemplate DataType=…` + `ContentControl Content="{Binding CurrentPage}"`，工具走到 DataTemplate 就停 → 44.2%。同一個資源範圍裡（**含宿主自己的 Resources**：Kindling 把範本寫在 ContentControl.Resources，第一版只找子孫、漏掉它）Content 綁定且沒有自己範本的元素、ItemsSource 綁定且沒有 ItemTemplate 的清單只有一個、而且是 ContentControl／ContentPresenter → 從它接著走（`WidthResolver.TypedTemplateHost`）。好幾個、沒有、App 層級的 → 照舊在範本裡，原因寫幾個。副作用：原本「到根都沒上界」的位置現在走得到視窗寬，旁邊的未知鄰居變成真的擋路者（Kindling「✨ 新生成」） | 回報 5、LayoutOracle「typed template:」 |
| 172 | **樣式的附加屬性不是元素自己的屬性，TemplateBinding 要用同一套名字** | Setter 的 `Property` 一律取最後一段 → `hc:IconElement.Width=12` 變成「這個元素寬 12」。擁有者是 WPF 元素型別（反射列出的清單，只比名字不比命名空間：`hc:ScrollViewer` 是同名的衍生類別）或樣式的 TargetType 才去掉（`PropertyName.Normalize`）。⚠ `{TemplateBinding hc:IconElement.Width}` 也截成 Width，兩邊剛好錯得互相抵銷 —— 只修一邊會壞掉；沒人設時預設值在程式碼裡，是不知道。`Canvas.Width`、`Control.Width` 設在 TextBlock 上 WPF 照吃（同一個 DependencyProperty），LayoutOracle「attached setter:」14 案。語料的 finding 沒有變化（這些位置本來就卡在別的原因），所以另外把「去前綴」整段拿掉跑一次：五個專案立刻變，證明語料看得到該留的那一半 | XamlA11y 的語料 → nuget.org 0.12.0 實跑 |
| 173 | **ignore 註解不能只看最近的那一個** | XamlContrast、XamlKeys、XamlA11y 各有自己的 ignore，會疊在同一個元素上；最近的不是 xamlfit-ignore 就放棄 → 失效。跳過別的註解與 PI；內容（元素、被註解掉的元素〔註解以 `<` 開頭〕、非空白文字，CDATA 也算）就停，更遠處有自己的標記時不壓、算進 `InvalidIgnores` 警告 —— 把草稿註解掉不能讓 ignore 默默改壓正文。最靠近的 `xamlfit-ignore` 說了算，無效也不往更遠的找。註解要以 `xaml…-ignore` 開頭（「TODO 拿掉 xamlfit-ignore」不是）。四支工具同一條規則（2026-11-24 定） | 四支實跑 |
| 174 | **`<Style.Setters>` 是另一種寫法，不是另一個東西** | 只讀 `<Style>` 的直接子元素 → 整個樣式等於什麼都沒設（漏報那一邊）。語料有 14 個檔案這樣寫（5 個是 WinUI），沒有一筆 finding 改變（抽樣看到的是背景、資料列的範本、或值等於沒設的 Width=Auto），所以靠 LayoutOracle「Style.Setters:」5 案證明。觸發器的 `<Trigger.Setters>` 不算基底值 | 修坑 172 時讀到 |
| 175 | **repo 寫的屬性名不能直接當 XName** | TabStripPlacement 觸發器的 `Property="hc:Foo.Bar"` 帶冒號 → XmlException、整支工具當掉；`Border.Padding` 則設成沒人讀的屬性 → 內容區多算。一律先過 `PropertyName.Normalize`，不合法的名字就說量不到 | 修坑 172 時讀到 |
| 176 | **插入文字時留下一個孤立的歸位字元，本機綠、CI 紅** | 把區塊接進 CRLF 檔案時，先把換行換成 CRLF、再去掉結尾的換行字元，結尾就剩一個歸位字元。那條 expect_output 的字樣後面因此多一個看不見的字元，grep 永遠對不上 —— 那一條斷言等於沒在檢查。**Windows 的 Git Bash 會把行尾那個孤立的歸位字元吃掉、Linux 的 bash 不會**（實測在一個引號參數後面加一個歸位字元，Git Bash 印出來的參數是乾淨的），所以 verify-cli.sh 本機全綠、CI 的 build 紅 —— 這次是本機那一邊在說謊。去掉結尾要連歸位字元一起，插完掃一次「歸位字元後面沒有換行」（正規式 \`\r(?!\n)\`；這一輪四個檔案都有）。⚠ 寫這一條本身也踩到：JS 字串裡的轉義會變成真的控制字元，而 git add 過的壞內容 checkout -- 還原不掉（要 checkout HEAD --） | PR #35 的 CI |
| 177 | **CorpusRender 的 `visible` 不是共用格式的 `actualWidth`** | 那一格是「畫出來的字有多少沒被裁掉」，只看真的裁切（LayoutClip、ClipToBounds、ScrollContentPresenter）；格式的是「這段字有多少空間可用」。`TextTrimming` 不是裁切（WPF 把字縮短），所以被省略號截掉的那一格 `visible` 等於需要的寬度 —— 跟第一支產出端差 37 px。八格裡有五格兩者剛好一樣，對錯了也看不出來。`ScreenOut.AvailableWidth` 另外算：一路往上取每一層版面框的交集（XamlA11y 坑 87 同一條） | 兩支產出端逐筆對照 |
| 178 | **換行的字 `requiredWidth` 格式沒寫明是哪一個** | 這支原本交最長那一行（60.88），第一支交單行的（97.49），兩個都講得通 —— 這是格式的缺口，不是哪一支錯。選單行：第一支已經這樣做、格式有 `lineCount` 讓消費端看得出它換行了、而 XamlFit 靜態算出來的也是單行寬度（換行後最長那一行跟它對不起來）。格式那邊要補一句話 | 同上 |
| 179 | **一個控制項裡好幾塊字、或好幾段 Run，不能挑一組交** | 第一版交了兩筆第一支刻意不量的：兩段字型不同的 `Run` 寫出「Saveas」（空白掉了）配系統預設字型（兩段都不是用它畫的）；一個按鈕裡兩個 TextBlock 只量第一個卻以整個控制項的名義交。格式一個控制項只放一組字型值，挑一組就是替消費端做判斷 —— 第 1.9 條「缺的那一段代表沒量」才是誠實的答案。兩道關：這個控制項底下畫出字的元素只能有一塊、而且不能是多段 Inline 拼的 | 同上 |
| 180 | **`combination` 的八格全部必填，而比對的鍵是 `scenario`** | 只寫 screen 與 theme，消費端回「cannot read screen data: invalid combination」就停住，一條規則都沒進；而格式裡根本沒有 `screen` 這一格。同一輪還踩到 `fontWeight` 是整數 1~1000 不是 `"Normal"` 字樣（回「invalid controls」，不說是哪一格）。新的產出端寫完先拿消費端讀一次，不要只拿 schema 看 | 消費端實跑 |
| 181 | **沒有 `x:Name` 的控制項，匯出的 id 指名不到** | 退回 `line<行號>` 是**位置型**的：改一段無關的 XAML 就重新編號（跟 baseline 鍵刻意不含行號同一個理由），而版控裡的情境清單（`expectations.json`）的 `requiredControls` 與 `controls` 就是用 id 指名控制項的。而且第一支產出端（XamlA11y 的 `uiaoracle`）退回的是 `n<序號>`，兩支的退路**互相也對不起來**：拿 Cornea 的 `SetupGuideWindow` 逐筆比，六筆量測全一致，但那六列是**照字與文件順序手工對起來的**，不是照 id join 的。XamlAudit 的 1.8 因此定了「要寫進情境清單的控制項必須有 `x:Name`」，而這裡的工作是**把數字印出來**：指名不到不能是靜默的 | 真 App 實跑（Cornea）+ 兩支產出端對照 |
| 182 | **兩支產出端畫的視窗大小不一樣** | 第一支的沙箱固定 1200×900，CorpusRender 照 XAML 宣告的（Cornea 的 `SetupGuideWindow` 是 500×368），所以 `combination.size` 不同。那一次六個按鈕都照內容決定寬度所以沒差，但**任何寬度取決於視窗的元素，兩支一定會分岔**。固定案例的視窗寫了尺寸，所以剛好一樣 —— 這一條在固定案例上看不到 | 真 App 實跑（Cornea） |

| 183 | **容差 0.5 不是「驗證過的安全值」，是「這批樣本剛好都在裡面」** | 2026-12-09 拿三個真 App 校準（264 筆對帳）：238 筆差 0、最大 0.32 DIP，看起來 0.5 很寬鬆。但差值不為 0 的 16 筆**全部**是字串裡有 emoji，每一段恰好 0.02 em。已知誤差是 `0.02 × 字級 × emoji 字數`，**兩個 emoji 配 16pt（0.64）或一個配 32pt 就超出 0.5，會誤報 exit 3**。**2026-12-10 查到原因並修掉了（見坑 184），那 16 筆歸零。** 但這一條沒有過期：容差守的是**未知**的誤差，修好之後還是不要調大 —— 調大會連著放寬另外 248 筆現在差 0 的字（憲法第 4 條：假警報會讓人把閘門關掉） | `docs/校準紀錄.md`（三個 App、41 個畫面） |
| 184 | **只有 Regular 一個字重的字型，WPF 會自己合成粗體，而且把每個字加寬 0.02 em** | 坑 183 那 0.02 em 的來源。**原本猜的「彩色字層（COLR／CBDT）進位寬度跟 hmtx 不同」是錯的**：`FormattedText`（Ideal）與 `TextBlock.DesiredSize` 兩條路、15 個字串實量，跟字型表加總最大只差 0.003 DIP。真正的原因是**字重** —— 校準那批是按鈕文字（SemiBold 600），而 `Segoe UI Emoji`／`Segoe UI Symbol`／`Segoe MDL2 Assets` 都只有 Regular，WPF 只能合成粗體，每個字加寬 0.02 em（同一個 `✓`：400 是 11.983、600 是 12.303）。⚠ **門檻是要求字重 550，不是 600**（實量：500 不加寬、550 加寬）。⚠ **是每個字一次，不是每段一次**（`✓✓✓` 寬 3 × 0.02 em）—— 那 16 筆每段剛好只有一個 emoji，所以兩種說法在那批資料上分不開。⚠ **是字面的性質，不是後援的性質**：直接拿那些 face 當基底字型也一樣加寬。修法是 `FontMetrics.SyntheticBoldUnits` 加在 `TryAdvance` 裡（一個地方改，所有量測路徑都對；字距與叢集差值是「差」不是「寬」，不走那裡）。⚠ Display 模式沒量過，那條路明說量不到；⚠ 只在 upem 2048 上量過 | `docs/校準紀錄.md`「原因」、`FontMetrics.SyntheticBoldUnits`、`FontResolverTests` 的四個案例 |

| 185 | **`ActualHeight` 不是「框有多高」，所以「換行又沒被切」當成通過是一句假話** | 量測入口原本 `if (text.IsMultiLine) { Decided++; }`。2026-12-10 拿真的 WPF 量（`LayoutOracle --vertical`）：宣告 `Height="40"` 的 TextBlock 排 8 行，**`DesiredSize` 是 40 而 `ActualHeight` 是 121.92**（整段文字的高度），而且 glyph 一個都沒少 —— 也就是 **`clipped` 是 false、字卻掉在框外面**，外層會裁的話整段看不見。所以「沒被切」完全不代表放得下（單行的坑 72 同一回事，只是垂直的）。⚠ **不要改成自己算**：`lineCount × 行高 == actualHeight` 是**恆等式**（實測每一案都相等，因為 `actualHeight` 就是文字自己的高度，不是框的高度），相減永遠得到 0。要判這件事得先有「祖先交集的可見高度」—— 寬度那一側有（`actualWidth` 就是），垂直的共用格式沒有。現在走 `UnverifiedHeight`（計數、不擋門） | `LayoutOracle --vertical`（9 案）、語料 49 個專案 |
| 186 | **`VerticalClip` 是 Fail 級，卻一個 WPF 對照案例都沒有** | 它是分析器裡唯一會擋別人 PR、卻沒有真值撐著的規則（憲法第 3 條），而且行高用的是度量表的 hhea 公式，LayoutOracle 自己量換行用的是另一條（`FontSize × FontFamily.LineSpacing`）—— 兩條對不上的話誤報會直接擋版。2026-12-10 補了 `--vertical`：三支字型逐位元組相同（`(asc − desc + gap) / upem`，差 0.00E+000），**含一支 lineGap 不是 0 的（Consolas 350）**，不然公式裡那一項等於沒驗到。⚠ 那支不在 `Program.LoadFonts` 的清單裡，而那份清單餵著另外 285 個寬度案例 —— 所以 `Vertical.Metrics` 自己去系統字型資料夾讀，**不要為了這一關去動 `LoadFonts`**。⚠ **少一支字型報 SKIP、不報紅**：正黑體 UI 是繁中 Windows 才一定有的，在別的機器上找不到它而判紅，是為了跟這一關無關的理由擋人。但「沒有 WRONG」不可以等於通過（憲法第 2 條）—— 所以迴圈後面另外擋兩件：**驗到 0 支**、以及**驗到的全部 lineGap 都是 0**（實測把清單改成只有 Segoe UI 就會紅）。⚠ **`LayoutOracle` 整支在 CI 裡一次都沒跑過**（`ci.yml` 的 `windows` job 只有 `dotnet test`），285 個舊案例也一樣 —— 所以這一關只在有人手動跑的時候守得住，寫在「驗收怎麼跑」裡。要讓它進 CI 得先確認 runner 上有哪些字型 | `LayoutOracle --vertical` |
| 187 | **說明文案講「所以尾巴被裁掉」，而實測不是** | `VerticalClip` 的 `RuleDoc` 原本寫 "so the tail is cut off"。語料裡 91 個宣告高度的換行元素，只有 35 個同時開 `TextTrimming`（WPF 唯一真的會裁的形狀）—— 另外 56 個是**溢出**，字照畫、看不看得見取決於祖先會不會裁。標題「放不進寫死的高度」是對的，所以改的是說明不是判定（沒有 baseline 變動） | 語料 + `--vertical` |
| 188 | **根元素帶前綴的 Avalonia 檔會被當成 WPF 分析，而且 `Marked: true` 讓鄰居投票救不回來** | `DialectOf` 只讀 `root.Name.NamespaceName`。`<cont:BaseWindow xmlns="https://github.com/avaloniaui" xmlns:cont="clr-namespace:…">` 的根元素住在 `clr-namespace:` 那個命名空間裡，所以 `ForeignDialects` 的三個記號一個都不中；接著掃到 `clr-namespace:` 就回「WPF，而且有記號」，有記號就不進 `ResolveAmbiguousDialects`。 ⚠ **這支跟 XamlA11y 的 `DialectOf` 是逐行一樣的副本，所以同一個洞兩支都有**（那邊是坑 99，2026-12-16 先修）。 ⚠ **順序也是修法的一部分，不是順手整理**：`using:`／`clr-namespace:` 那個啟發法排在前面，所以一個宣告 avaloniaui 又帶 `using:` 前綴的檔會先被判成 WinUI/UWP —— imageglass 63 個檔裡有 **41 個**就是這樣。修法是把「根元素自己的命名空間」與「根元素宣告的預設命名空間」兩道擺到那個啟發法**前面**。 ⚠ **這支的災情是「文字位置真的被拿去量」，不是只有歸類錯**（拿 XamlA11y 的語料實跑 `budget`）：sukiui **92 個文字位置** 被當 WPF 量（修後 0）、ursa 8 個（修後 0）。那些位置用的是 WPF 的內距表、預設字型與版面規則，而 Avalonia 是另一套 —— 算出來的像素預算是編的。 ⚠ 方言歸類：imageglass `Avalonia 20 + WinUI/UWP 41` → `Avalonia 63`、sukiui 216 → 219、ursa 320 → 324、netsparkle 10 → 14。 ⚠ **這支沒有語料腳本**（`scripts/` 底下七支 verify 都不含語料），所以上面的數字是借 XamlA11y 的 `~/.xamla11y-corpus` 跑的。**借來的語料不是這支的回歸守門** —— 要有自己的才算。 ⚠ 兩條測試是最小對照：同一份內容，只差根元素的前綴。第二條（前綴綁到框架命名空間）守的是 `DialectOf` 的第一道比對，語料裡那種形狀 0 個，留著的理由是方向。兩道各自變異過，各紅 1 條。 | 借 XamlA11y 語料實跑（5 個 Avalonia 專案）+ 最小對照 |
| 189 | **示範專案一條「卡住」的理由都沒有，而語料有 232 種** | `verify-demo.sh` 凍的八個計數跑在 **2 個 XAML 檔、10 個文字位置**上，解析率 100%、卡住 0。語料（55 個專案、8,320 個檔）卡住 **9,966 個位置、232 種理由**，**示範專案一種都沒有**；那 232 種收斂成 80 個樣板，`tests/` 底下**一個都沒有**字面出現過，整個 repo 只有三處斷言 `BlockedSites` 的數字。也就是**「工具沒看到」那一半幾乎沒有回歸守門**，而憲法第 2 條要分開的就是這一半。⚠ **「度量檔不能進 repo」擋不住語料比對**，它只擋住「凍住真實像素」：repo 裡本來就有一份合成度量，⚠ 但**直接拿示範那份跑語料會量到 0 筆、解析率 0%**（它只有 `XamlFit Demo Sans` 一個家族，語料寫的是 Segoe UI），**凍下去就是一張全 0 的表** —— 空的結果長得跟乾淨的結果一樣。修法是同一張寬度表**換名牌**（`--corpus`，18 個家族）：mahapps 量到 26／26 跟真度量一樣、playnite 1／1 一樣、screentogif 157／172 差 15（真 Segoe UI 多了合成那份沒有的字面與文字系統）。兩輪重跑逐位元組相同，`budget` 是純算術、Linux 跑得動。⚠ 本機匯出整個字型資料夾 **20 分鐘以上**，加 `--family` 限定家族 **24 秒** | 2026-12-16 實測 55 個專案 |
| 190 | **「這個檔是 WPF」沒有正面的記號，所以光禿禿的 WPF 檔會被鄰居投票投成別的框架** | WPF 與 WinUI 共用同一個預設 xmlns，所以 `DialectOf` 判得出 Avalonia／MAUI／Xamarin，判不出 WPF —— 一個只有 `xmlns` 與 `xmlns:x`、**沒有 `clr-namespace:`** 的 `<Window>` 是「沒有記號」，`ResolveAmbiguous` 會照同目錄的多數把它算成 Avalonia。⚠ 寫「幾乎都不是 WPF」那道門的測試時**連踩兩次**：`mostly-foreign`（1 WPF ＋ 19 Avalonia）變成 0% WPF，走的是舊的「一個都不是 WPF」那條路、新的那條根本沒被測到；`mixed-enough`（5 WPF ＋ 5 Avalonia）變成 0% 然後**紅在不該紅的地方**。兩個案例都「看起來過了／看起來紅了」，理由卻是錯的。**fixture 裡的 WPF 檔一定要帶 `clr-namespace:`**（真實專案幾乎都有，所以這是 fixture 特有的陷阱）。⚠ 這也說明為什麼那道門不能只看 `Foreign.Count == Files`：投票一翻，兩邊的計數都不是你以為的那個 | 2026-12-16 寫 `verify-cli.sh` 的新案例時 |
| 191 | **Avalonia 走的是「改寫成 WPF 再交給同一個引擎」，所以每一個沒改寫的東西都要變成量不到，不是被當成 WPF** | `AvaloniaRewrite` 只把對照程式驗過的元素換成 WPF 的命名空間；其他的放進 `urn:xamlfit:avalonia-unmodelled?<原因>`，內距表回「不知道」並帶原因。⚠ 加一個元素進 `Mapped` 之前先在 `prototype/AvaloniaOracle/Layout.cs` 加案例（`--layout`、`--only <名稱>`、`--tree "<body>"` 印視覺樹）。⚠ 掃描器有兩趟：外面那趟（WPF）遇到 Avalonia 的檔跳過、裡面那趟（`ScanOptions.NativeDialect`）遇到別的方言的檔跳過，結果在 Rescan 併起來；⚠ 判方言的第一個迴圈刻意用 `SafeXml.Load`，不能改成 `LoadXaml`（改寫過的根元素會被判成 WPF） | AvaloniaOracle `--layout` |
| 192 | **對照程式量 TextBlock 的可見寬度要用上一次的量測約束，不是 Bounds** | 靠左的 TextBlock（CheckBox 裡）Bounds 縮到字的寬，看起來永遠放得下。用 `LayoutInformation.GetPreviousMeasureConstraint`，再夾 MaxWidth／Width、扣 Padding、跟會裁切的祖先取交集 | AvaloniaOracle `--layout` |
| 193 | **Avalonia 的 Run、Span、LineBreak 在 `Avalonia.Controls.Documents`，不在 Controls** | 產生內距表時沒列進「沒有範本」，TextBlock 裡的 Run 全部變成「表裡沒有」。用反射掃 Documents 命名空間。`ScrollViewer AllowAutoHide="False"` 的捲軸佔 16 px（預設疊在內容上、佔 0）→ 不是 True 就量不到 | AvaloniaOracle |
| 194 | **主題的範圍是 App.axaml 的資料夾，不是整個掃描範圍**（2026-12-23 起一套主題一趟：每個 App 由它套的那一套負責，Fluent 那一趟另外收沒有 App 的檔） | 第一版只要有一個 App 不套 FluentTheme 就擋全部：avalonia repo 的 ControlCatalog 用自己的主題，1,030 個別的 App 的 TextBlock 一起被擋。不在任何 App 底下的檔（控制項函式庫）不知道被誰用 → 量不到。官方另外發的控制項套件（ColorPicker、DataGrid）的 Fluent 主題不算外部引用（sukiui 被它擋過）。WPF 的外部佈景偵測不在 Avalonia 那一趟跑（MergeResourceInclude 被當成外部佈景、還印 WPF 的建議） | 13 個語料專案實跑 |
| 195 | **只把字寬進位、不把上界捨入，會在剛好放得下的地方報溢出** | 第一版取 100%～200% 五種縮放的最大進位值：avsamples `TextBlock Width="70" Text="Rectangle:"` 報需要 70.4（125% 時 88 對 88 裝置像素，其實放得下）。Avalonia 在那些縮放連 Width、欄寬也捨入。只進位 100%；其餘是不到一個裝置像素的捨入差，跟坑 77 同一類，不報 | 語料 `check --source-only` |
| 196 | **解析失敗的 Avalonia 檔要留在 Avalonia 那一趟** | 方言分配時只保留讀得進來的檔，壞掉的檔兩趟都跳過、解析失敗數是 0 —— 坑 13 又一次。單元測試抓到的 | `AvaloniaMeasureTests` |
| 197 | **WinUI 3 與 UWP 的 XAML 分不出來，專案檔才分得出來 —— 而語料原本沒抓專案檔** | 同一個預設命名空間、同樣用 `using:`，內距卻不同（WinUI 3 的 Button 24、UWP 的不是）。`XamlScanner.SeparateWinUi3`（2026-12-23 改名 `SeparateWinUi`，UWP 也分了，見坑 204） 看往上最近的 .csproj／.vbproj／.vcxproj（或它吃到的 Directory.Build.props）有沒有 `Microsoft.WindowsAppSDK`／`UseWinUI`；Uno、UWP、找不到專案檔的照舊點名不分析。⚠ **第一次跑語料是 0 漂移**：`corpus-fetch.sh` 只抓 XAML 與 .resx，powertoys 的 277 個 WinUI 檔全部「認不出是哪一種」。加抓專案檔之後才看到差異（powertoys 量到 6 → 29、卡住 28 → 609）。專案檔也餵 `PackageVersions`，所以 WPF 那邊幾種佈景理由的位置數也跟著變 —— 拿 main 跑同一份新語料確認那一半不是這次的程式改的 | 語料（powertoys、autodarkmode） |
| 198 | **WinUI 的 TextBlock 回報的寬度是整段字，不是看得見的寬** | 放不下時 `ActualWidth` 比留給它的空間寬，超出的部分被版面裁掉。對照程式第一版照 Avalonia 的「取兩者大的」算看得見的寬：Button 裡 388 對工具的 176，看起來全部偏保守，其實是對照程式量錯。有限的時候看得見的就是留給它的空間；ScrollContentPresenter 給無限寬時才用字自己的寬 | WinUiOracle `--layout` |
| 199 | **WinUiOracle 的三個雷** | `dotnet build` 最後一定印一個假的 MSB4062（看 exe 在不在）；Loaded 裡丟例外 App 直接死掉、什麼都不留 → 錯誤寫進輸出檔；`XamlReader.Load` 讀不了 `x:Bind`（要編譯）→ 對照時 WinUI 那邊換成 `{Binding}`、工具那邊照原樣讀 | WinUiOracle |
| 200 | **「範本被換掉」要在框架前綴之前判** | 原因長這樣：`chrome of <ToggleButton> is unknown: style … replaces the ControlTemplate, and …（chrome of <ContentPresenter> is unknown: WinUI: …）`。`NormalizeReason` 先找 `WinUI: ` 的話，名字是外面那個、原因是括號裡那個，連右括號都帶著（語料 powertoys 4 種理由）。WPF 的理由一個都沒變（語料比過） | 語料（powertoys） |
| 201 | **`x:Uid` 的字不是 XAML 上寫的字** | WinUI 執行時 .resw 的值蓋過 XAML 的字面值（XamlA11y 第十一輪量過，空字串也贏）。照字面值量就是量一段畫面上沒有的字 → 改寫成資源鍵 `Uid.屬性`（`{loc:Uid …}`）；指到別份 .resw 的（`/Other/Key`）量不到。2026-12-23 起讀 .resw（坑 210） | XamlA11y 坑、改寫時讀到 |
| 202 | **Semi 的按鈕用 SemiBold 畫字，照 Regular 量會量窄** | 第一次拿 Semi 的表跑 `--layout`：5 案 OVER（Button、ToggleButton、RepeatButton 那幾案），每一案窄 1～2 px。Semi 的 Button 樣式設了 `FontWeight=600`（`--fonts` 量的：家族、字級跟 TextBlock 一樣，只有字重不同）。表多一個 `fontWeight`，改寫時補在**沒寫字重**的元素上：那是樣式的 Setter，本地寫的（`FontWeight`、`TextElement.FontWeight`、屬性元素）蓋得過、容器繼承下來的蓋不過 —— 產生器另外驗「本地 `FontWeight.Thin` 會贏」才記，不贏就整份不產（不知道那個字重從哪來）。補完 0 OVER。⚠ Fluent、Simple 量出來沒有不同字重，表沒有這一欄 | AvaloniaOracle `--layout`、`--fonts` |
| 203 | **Semi 的內距三版相同，資源鍵不同** | 12.0.1、12.1.0.1、12.2.0 各建一份 oracle（`-p:SemiVersion=…`），內距表與字重逐格相同；`themeResourceKeys` 不同 —— 12.0.1 多 5 個 Expander 的鍵（後來拿掉），兩個舊版都少了一大批 12.2.0 才有的。只用 12.2.0 的鍵的話，釘 12.0.1 的專案（語料的 ursa）重新定義 `ExpanderContentMargin` 不會被擋 —— 漏報那一邊。表的鍵是三版的聯集：產生器 `AVALONIA_ORACLE_UNION_KEYS=<別版產的 json>;…` 併進來，note 寫明是哪幾版。⚠ 換版本建置之後一定要用預設版本再 `restore` 一次，不然 `obj/` 停在舊版 | AvaloniaOracle `--chrome-json` × 3 版 |
| 204 | **UWP 用哪一套樣式要看 App.xaml，專案檔只說得出「是 UWP」** | 同一個 UWP 專案，App.xaml 合不合併 WinUI 2 的 `XamlControlsResources` 決定 Button 是 20 還是 24；合併的話 2.7 與 2.8 的 ListViewItem 又差 4。`XamlScanner.UwpDialectOf` 一個專案一個方言：系統、2.7、2.8 三趟各一張表，其他的回帶原因的方言名（它不是任何一趟的方言，所以照樣點名）。⚠ **引用了 Microsoft.UI.Xaml、App.xaml 卻沒合併的，不准退回系統的表**：可能在程式碼裡合併，照系統的量 Button 少扣 4 px。⚠ 版本只看前兩段：UWP App 執行時用的是機器上那一版的框架套件，不是 NuGet 釘的那個修訂號 | UwpOracle `--env`、`--chrome-json` |
| 205 | **免註冊 WinRT 只在 manifest 旁邊找 DLL** | UwpOracle 啟用 `Microsoft.UI.Xaml.Controls.XamlControlsResources` 回 0x8007007E（找不到模組），而 `NativeLibrary.TryLoad` 直接載同一支 DLL 成功、`SetDllDirectory` 加 VCLibs 也沒用。`ACTCTX.lpAssemblyDirectory` 對 `<activatableClass>` 的 `<file>` 不管用 —— 要把 DLL 複製到 manifest 所在的資料夾（`%TEMP%/uwporacle-winui2/<版本>/`）。接著兩個 E_FAIL 也是環境：框架的 `resources.pri` 要放在 exe 旁邊（XamlControlsResources 的建構子要它），WinUI 2 的範本用到它自己的型別，Application 要實作 `IXamlMetadataProvider` 轉交給 `XamlControlsXamlMetaDataProvider`（`TypeName` 在 C# 投影成 `System.Type`） | UwpOracle |
| 206 | **WinUI 2 的表不能拿 WinUI 3 的代替，2.7 的也不能拿 2.8 的代替** | 量出來逐格比：Button 家族、ComboBoxItem、TextBox 三者一樣，但 DropDownButton 42 對 WinUI 3 的 44、SplitButton 52 對 58，ListViewItem 2.7 是 24、2.8 與 WinUI 3 是 28。noTemplate 也差兩個（UWP 55、WinUI 3 57）。⚠ 目前 `WinUiRewrite.Modelled` 沒有 ListViewItem，所以 2.7 與 2.8 在版面上還分不出來 —— 差別只在表上，`UwpMeasureTests` 寫明了 | UwpOracle `--chrome-json` × 3 |
| 207 | **系統的 UWP 樣式跟著 Windows 走**（2026-12-23 在 Windows 10 那一代也對過了，見表尾） | WinUI 2 的表量的是框架套件（跟 Windows 版本無關）；系統那張量的是 26300 的 `Windows.UI.Xaml`。表頭的 theme 寫著是在哪一版量的，README 寫在已知限制。要在 Windows 10 上確認就拿那台跑一次 `--chrome-json` 比 | — || 208 | **WinUI 的 ComboBox 寬度不往內容傳** | 量 ComboBox 的內距要看**顯示選中項目的那個 ContentPresenter**（`HorizontalContentAlignment=Stretch`、Width 300 → 300 − ActualWidth），不能從內容寬推回去：WinUI 3 與 WinUI 2 都是 50、UWP 系統樣式 44（含下拉箭頭那一欄）。⚠ `Auto` 欄裡的 ComboBox 寬度照**選中的那一項**決定（WinUiOracle「auto sibling combobox」量出 316.6），所以那種位置刻意維持量不到 | WinUiOracle、UwpOracle `--chrome-json` × 4 |
| 209 | **樣式設的 `Spacing`／`ColumnSpacing` 以前被當成 0** | autodarkmode 的 `Styles/CustomStyles.xaml` 用樣式設 StackPanel 的 Spacing：WinUI 實際 343、工具 363，是高估。`WinUiRewrite` 在改寫時給每個面板留一個記號（`urn:xamlfit:winui-consumed`：applied／dropped／none），`WidthResolver.StyledSpacing` 看到 none 才去問樣式 —— 本地寫的已經換成邊距或空白欄了，不能再扣一次。為垂直面板寫的 Spacing 被樣式改成水平（記號 dropped）也量不到。`ColumnSpacing` 換成空白欄（第 c 欄 → 2c、跨 k 欄 → 2k−1）；子元素的欄號讀不出來、或**同一個檔有 Setter 設 `Grid.Column`**（改寫看不到它會把子元素搬到哪一欄）→ 那個 Grid 量不到 | WinUiOracle `--layout`（樣式案例 4 個）、語料 autodarkmode |
| 210 | **.resw 屬於一個專案，不是整個 repo** | PowerToys 一個 repo 幾十個模組各有一份 Resources.resw，同一個鍵是不同的字。x:Uid 的鍵前面帶專案檔的相對路徑（`src/App/App.csproj\|Key.Prop`），.resw 照它往上最近的專案檔歸屬（巢狀專案各算各的）。⚠ `{loc:Uid …}` 的鍵帶 `/` 與 `\|`，舊的 LocExtensionRegex 只收 `[\w.]` 會截在第一段 —— `UidKeyRegex` 要排在它前面。⚠ 列舉要從**掃描根**走一次（`--exclude` 是相對掃描根比的），第一版從每個專案資料夾走、排除的資料夾照樣讀（測試抓到，變異過）。來源語言是專案的 `<DefaultLanguage>`，沒寫是 en-US。⚠ 2026-12-23 起語料抓 .resw（7 個專案 57 個檔）。加抓之後凍結表只變一個位置（powertoys 的 .resw 字是「1」→ 符號），因為 `budget` 算可用寬度、不看字 —— **語料 0 漂移照樣不代表譯文那半有被跑到**（語料的 powertoys 只有 en-US 的 .resw、autodarkmode 的 .resw 沒有 XAML 用 x:Uid），那一半靠單元測試。要確認讀到了就用 `--sites` 看 x:Uid 位置的字（powertoys 1,303 個，「Cancel」「Bands」⋯） | 單元測試（`WinUiMeasureTests` 的 .resw 那一組） |
| 211 | **文字元素自己有 Width 時，上面的擋路者被忽略**（2026-12-23 修了） | 以前 `Open()` 的 `_best && _anchored` → Known：「作者明確決定了框的大小，外層算不出來時仍然採用它」。但太寬的元素保持原寬、被外層裁掉（坑 72）：水平 StackPanel 裡 `Width=360` 的 TextBlock、前面有兄弟與樣式設的 Spacing，WinUI 343、工具 360（高估）。現在擋路者**之後還有上界**（`_boundAfterPending`）時回「量不到、最多 Width」（坑 166 的 `UpperBoundPx`）；擋路者上面一路到根都沒有上界（沒東西裁它）照舊 Known。⚠ 不只明寫的 Width：Closed() 的固定欄、UniformGrid 格子也是 anchored（mahapps 的 Flyout Width=500 外面是讀不懂範本的 FlyoutsControl → 格子裡的按鈕也變卡住）。語料 12 個專案約 60 個位置從量到變卡住，抽查 nugetpe（自訂視窗類別的內距不明）、mahapps 都是真的不保證放得下。測試 `BoundsAreCapsTests` 兩條各變異過一次 | WinUiOracle「own width under style spacing」「own width beside an auto sibling」（拿掉修正兩案都 360 對 343／360） |
| 213 | **只知道上界的位置不經過字型檢查** | 坑 166 的 `UpperBoundPx` 在 `FinalWidth` 第一行（`Status != Known` 就回傳）就出去了，`FinalFont` 沒跑：check 拿上界判溢出時，綁定的 FontFamily／FontSize 照預設值量、度量檔沒有的家族照樣量。現在有上界的位置也過 `FinalFont`，讀不出來就換成字型的原因、拿掉上界；範本畫的字讀不懂（`drawn.Unknown`）時上界也拿掉。坑 211 讓這種位置變多才看到（`ScannerTests` 三條字型繼承的測試紅了）。語料約 160 個位置的理由從「同一排有讀不懂寬度的兄弟」換成 FontFamily／FontSize 讀不出來 | 修坑 211 時的單元測試 |
| 212 | **FluentAvalonia 與 SukiUI 量過，結論是靜態量不了** | FluentAvaloniaTheme（3.1.0）在 App 啟動時用 IUISettings 問 Windows 的系統字型（DLL 裡有「Segoe UI Variable」「Segoe UI」兩個字串，這台 Windows 11 上 `--fonts` 每種控制項都是 Segoe UI Variable）—— 字型跟著執行的 Windows 走；內距 21 種有 11 種跟 FluentTheme 不同（Button 18 → 24、CheckBox 28 → 36），借不了 Fluent 的表。SukiTheme（7.0.1，疊在 FluentTheme 上）用內嵌的 Quicksand、按鈕 15 號 SemiBold，CheckBox 與 Label 卻留在 App 的字型：`--chrome-json` 直接拒絕產表。所以只把「認不得」換成真正的原因（`AvaloniaProject.UnmeasurableTheme`），比對命名空間（同名類別在別處不算）。⚠ Suki 的示範 App 報出來的是第一個擋路者（AvaloniaEdit 的外部樣式），不是 Suki 那句 —— 兩個都是真的。2026-12-23 起量不了的主題排在最前面（`Global(…, decisive: true)` 蓋過先記下的原因），示範 App 實跑 183 處都改報 SukiTheme | AvaloniaOracle `--fonts`、`--chrome-json` |
| 214 | **headless 量的 Avalonia 外框表，真視窗量過了：Mac 逐項相同，Windows 125% 差不到一個裝置像素**（2026-12-23，`prototype/AvaloniaDesktop`） | 內距表、字寬、`windowFrame` 一直是 headless 平台量的（UseHeadlessDrawing=false，縮放 1），真的桌面視窗沒對照過。同一份 `Generate.ChromeJson`（直接編譯 AvaloniaOracle 那份，不抄）改在 `UsePlatformDetect` 的真視窗跑：**macOS 27.2.1、Apple 晶片、縮放 2**：21 個控制項、捲軸、標頭、視窗外框跟 repo 裡的 `avalonia-fluent-chrome.json` 逐項相同（有 Inter、沒 Inter 各一次）；Window.Width 500 → 客戶區 500、FrameSize 500×328（標題列在上面、左右沒有框），`windowFrame: 0` 成立。**Windows 11、縮放 125%**：Button 18 → 17.6、Label 6 → 6.4、Expander 34 → 33.6 這類，全部是「進位到 1.25 的裝置像素」（22 px ÷ 1.25 = 17.6），`paddingMode`／`borderMode` 的 replace 也因為差了零點幾判不出來而消失 —— 那是量尺在非整數縮放下的捨入，不是內距變了。**字寬（Inter，7 段字 × 12／14／16／20 號）**：Mac 真視窗一律 ≤ headless、最多少 0.5（進位到半個 DIP，比 XamlFit 的進位到整數小 —— 工具不會低估）；Windows 125% 在 −0.8～+0.6 之間（進位到 0.8 DIP，有時比整數大），也就是坑 77 那一類「不到一個裝置像素」，`AvaloniaRoundingScales` 只放 1.0 的理由不變。沒有 Inter 時預設字型 Mac 是 Helvetica、Windows 是 Segoe UI（`facts/*-nointer-texts.txt`，那兩支的度量 XamlFit 沒有，只是記下來）。⚠ **不要因為 Windows 那幾格不一樣就改表**：表是縮放 1 的值，改成 17.6 等於把 125% 的捨入寫死給所有縮放。⚠ Mac 上建置只多下載 `Avalonia.Fonts.Inter`（2 MB）：csproj 關掉 `Directory.Build.props`（SourceLink 只為發佈），也不帶 Semi／Suki 那些主題套件 |
| 207 補 | **系統樣式在 Windows 10 那一代也一樣** | 2026-12-23 用一個只在探測分支 push 時跑的暫時 workflow，在 `windows-2022`（20348）與 `windows-2025`（26100）上跑 `uwporacle --chrome-json`：19 種控制項跟 Windows 11（26300）逐格相同。`--chrome-json` 不用度量檔，所以 CI 跑得了；`--layout` 要 Segoe UI 的度量（不進 repo），沒在 CI 跑 | GitHub Actions 探測（查完刪分支） |
| 215 | **Action 的 Run check 不寫 `working-directory:`** | 寫了的話 runner 在腳本**之前**就切進去：查連結（Validate inputs）跟「進去」分在兩步，順序一搬動就是先進、後查（連結指到網路分享時 Windows runner 先交出憑證）。現在自己 `cd -P` 進 Validate 查過的同一條路（相對路徑從 workspace 算、反斜線當分隔），進不去 → `::error` + exit=2。⚠ **不要拿掉 `-P`**：bash 預設的 cd 先照字面消掉 `..`，Linux 上 workspace 外面某個連結後面的 `..` 會進到沒查過的地方；Windows 的路徑本來就照字面解，所以**只有 Linux／macOS 的 CI 測得出來**（本機只有結構那條會紅）。`ActionPathTests` 兩條，各變異過 | XamlContrast 2.6.1 的發版後安全審查 |
| 216 | **重算的原料要全部用上：字型段落與寫明的換行** | ZeroCel 接進打包（2026-12-28）的兩點回報：`Recompute` 只用 `fontFamily` 量 `text`（第一段）。由別支字型補的符號（▾ ⏮ 🎵）一定對不上帳；多段的字第一段不是最寬時也一定對不上 —— 兩種都整份 exit 3，那是假警報。現在每一段（`continuation`）各量、取最寬，每一段再照 `resolvedFontRuns` 換字型量；段落的家族度量檔裡沒有 → 量不到（不對帳），段落長度加起來不是整個字串（含換行字元）→ 退回 `fontFamily`（量錯會在對帳時說出來）。版面捨入是整行一次。⚠ 測試的 `Text()` 預設 `requiredWidth` 改成最寬那段、段落蓋住整個字串；換回舊的 `Recompute` 時新的三條與幾條多段的舊案例一起紅 | ZeroCel 回報、`MeasuredTextTests` |
| 217 | **沒有字的控制項不進判定比例的分母** | ZeroCel 同一份回報：色塊、滑桿沒有 `text`，記 `no-text-section` 進分母，只有圖的畫面比例掉下去。現在一份**有量字**的紀錄（至少一個控制項帶 `text`）裡缺 `text` 的另外數（`MeasuredFitResult.Textless`、console 印 `left out: …`）。⚠ 不量字的紀錄缺 `text` 只代表沒量（格式 1.9），照舊是缺口 —— 往「沒有字」猜的話，任何不量字的產出端都能把控制項從分母拿掉。⚠ 清單點名的（`requiredControls` 或 `controls` 有政策）與同一個畫面別的主題量到字的照舊是缺口。同 XamlContrast 的 `Textless`，四件套同一個決定。變異驗過四個條件，各至少紅 1 條 | ZeroCel 回報、`MeasuredTextTests` |

### 中文輸出（`--lang en|zh-Hant`，`Report/Lang.cs` + `Report/Zh.cs`）

只動**主控台與 Markdown 報告**。形狀與語言代號跟 XamlKeys、XamlA11y 一樣（四支要站在同一個位子）。
⚠ 這支**沒有 HTML 報告**，所以翻的是兩種、不是三種；不要為了「對齊」在這裡補一個 HTML 寫手。

- **JSON、SARIF、MSBuild 診斷、CSV 刻意不翻，`--help` 與用法錯誤訊息也不翻。**
  那四支寫手連收語言的參數都沒有，所以不可能吐中文 —— `ChineseTests  .The_machine_readable_writers_cannot_take_a_language` 看的是**簽章**，以後有人為了「對齊」給它們
  加一個 `Lang` 參數會先紅。判定代號（`overflow` 這些）在任何輸出裡都不翻。
- **`fonts export` 不翻。** 它印的是度量檔的字型授權提醒（坑 153），翻錯比留英文糟。
- **認不得的語言代號是 exit 2，不是默默退回英文。** 退回英文的話，代號打錯會看起來像沒做翻譯。
  大小寫刻意嚴格（`zh-hant`、`zh-TW` 都拒收）：id 是介面，不是搜尋字串。
- **漏翻由測試擋，不靠人看。** 約 150 句，而且大半只在某個計數器非零時才印（沒有度量的字型、
  剖析失敗的檔、外部主題…），拿示範專案跑一次根本印不出來。`ChineseTests` **掃原始碼**：
  把每一個走 `Lang.Note`／`Lang.Message` 的字串字面值抽出來，洞換成 `@`，逐句去問翻譯表。
  加一句忘了翻就紅 —— 寫這道測試的時候真的抓到四處（內距建議那兩句、度量檔缺字那兩句）。
  - ⚠ **不要把 `L.Note` 套在 `L.Note` 的參數裡面。** 掃原始碼的抽取器會把巢狀的兩句看成一句
    （Markdown 的 `Cultures:` 那一行踩過）。先用區域變數把內層算出來。
  - ⚠ **一次呼叫可能有好幾句**（三元運算子的兩支），而**一句也可能被 `+` 拆成好幾段**。
    抽取器因此是「從頭貪婪取最長能翻的一段」。不要改成「每一段各自是一句」：拆開之後每一段都短，
    短句很容易誤中別的條目。字母數的門檻要套在整句上，不是每一段（`(@ of @)` 只有兩個字母，
    但它是上一段的後半）。
  - **沒有散文的那一支不要走翻譯。** `    {kind,-14} {n}` 只有判定代號與數字，
    把它加進表裡等於放一條恆等條目，而恆等條目會讓「翻到了」這件事失去意義。
- ⚠ **`Zh.cs` 的樣式不要加 `RegexOptions.NonBacktracking`。** 2026-12-10 實測：這種樣式
  （跳脫過的字面值 + `(.+?)`）它會回報 `Success == true` 而**擷取群組是空的**，貪婪／惰性、
  有無 `Singleline` 都一樣。不丟例外，只是每個數字從中文句子裡消失。改用比對逾時（1 秒）。
  ⚠ XamlA11y 的 `Zh.cs` 用 NonBacktracking 是**好的**（具名群組，實測擷取得到），不要照抄它那一行過來。
- **片段之間的分隔符號（`"; "`）自己不算「翻到了」。** 不然一句英文只因為分號換成全形就會被當成
  翻好了，交出去的是一句英文配一個中文標點。它在 `TryMessage` 裡是 `hit` 成立之後才套的。
- **表是從實際輸出建的，不是從 grep 字面值建的。** 縮排也算內容：第一版有三條的前導空白數字不對
  （`clipped but allowed` 寫了 4 個空白、原始碼是 2 個），照樣整行比對不到。

### 環境層級的坑

- **本機的 `python` 是 Windows 佔位捷徑**，會**卡在等 stdin** 而不是失敗。腳本一律用 `py -3`。
  （nuget skill 記過一次，這個專案又踩了一次。）
- **`node -e` 裡不要用 `require(絕對路徑)`** 讀 JSON，Windows 路徑會 `MODULE_NOT_FOUND`。
  用 `fs.readFileSync`。
- **XML 註解裡不能有連續兩個減號。** 寫 `dotnet run --project …` 在註解裡會讓整份 XAML 解析失敗。
- **`node -e "…"` 用雙引號時，字串裡的反引號會被 bash 當成命令替換**（`ListBox` 變成空字串，還印一堆 command not found）。
  寫進文件的文字一律放進用 Write 工具寫的 `.js`。
- **`--exclude` 與 `--only` 是兩套機制，不要「統一」掉**：`--exclude` 篩掃描（目錄不進去），
  `--only` 篩報告（全專案照舊掃完）。`--only` 不能改成「只掃那幾個檔」—— 樣式、字型、
  字串表與兄弟元素的寬度都在別的檔案裡，只掃一個檔會**靜默量錯**，那比沒有這個旗標糟。
  因此 `summary.files` 在 `--only` 之下會大於報告涵蓋的檔數，CLI 必須把生效的 `--only`
  印到 stderr 說明，不然兩個數字看起來自相矛盾（`ScanResult.Only` 的註解寫了全部理由）。
- **`ScanResult.Only` 不縮盲區清單**（`MissingFonts`、`ExternalThemes`、`Strings`）。
  少看一個資料夾不會讓缺的字型變齊，而縮小「工具沒看到什麼」正是讓人把「沒分析」讀成
  「沒問題」的方式。`PathFilterTests` 兩條測試釘著，改成跟著縮會紅。
- **目錄是雙語的，而 `RuleDoc.Full` 刻意只有英文。** 並排寫在同一個 `Lang.T` 呼叫裡（不走
  `Zh` 的樣式表：那張表的前提是「句子只在某個計數器非零時才印、要掃原始碼才問得到」，而目錄
  每一次都整份印出來）。⚠ `Full` 唯一的出口是 SARIF 的 `fullDescription`，進 GitHub 的
  Security tab、是給程式讀的 —— 翻它等於讓一個機器讀的輸出隨語言分叉。
  ⚠ 對齊的那幾欄（slug、判定、`[json only]`、框架名、退出碼）不翻：識別字，而且翻了欄就歪了。
  守門的方向跟報告那邊**相反**：`The_catalogue_is_translated_line_by_line` 要求「兩種語言長得
  一樣的行必須全部是那幾欄」，所以加英文而忘了中文會紅。左欄的空白數兩種語言各自算
  （「讀取」4 欄、「找到、點名、不分析」18 欄，都補到 28）—— 不是同一個補法。
- **`--rules` 與 SARIF 的規則清單是同一張表**（`Analysis.Rules.Catalogue`）。那張表原本住在
  `CheckReport.ToSarif` 裡；為了新目錄再抄一份，改了一邊另一邊就會靜靜變成舊文案，而 SARIF 進
  GitHub 的 Security tab，沒有人會把它跟 CLI 的輸出並排比對。`RulesTests` 釘著兩件事：兩邊同一份、
  以及**宣告給 SARIF 的種類剛好等於它的結果可能出現的種類**（多宣告會列出永遠沒有結果的規則，
  少宣告會吐出沒宣告過的 `ruleId`，那是不合規的 SARIF）。
  ⚠ 搬動的時候我把 `placeholder-mismatch` 的 fullDescription 順手改寫了一句，靠「搬完拿舊文案逐字比對」
  才抓到。已出貨的文案不要在搬動的同時改 —— 搬完先比對，要改另外一次改。
- **這支工具沒有一張 `DefaultSeverity` 表**，判定在分析時逐筆決定（`placeholder-mismatch` 同一種
  還有 fail 與 warn 兩個結果，看是多了索引還是少了）。所以 `Rules.DefaultSeverity` 印的是「這一種
  通常是哪一級」，而且九種都要逐一對 `CheckAnalyzer` 與 `ResourceAudit` 實際指派的值查過（測試釘著），
  不然目錄會變成一份沒人驗的文件。
- **目錄要講 SARIF 看不到哪三種，以及為什麼要講。** `reflow`、`hard-coded-text`（info）與
  `missing-resource-file`（專案設定）不進 SARIF，所以 GitHub 的 Security tab 永遠不顯示它們。
  使用者在那裡看不到就當成沒這回事 —— 那正是「沒分析」被讀成「沒問題」（憲法第 2 條），
  所以目錄標 `[json only]` 並印一句「an empty Security tab is not a clean project」，測試釘著那句。
- **`.axaml` 要掃，而且理由不是「支援 Avalonia」。** 這支讀 WPF；收 `.axaml` 是因為不收的時候,
  一個真正的 Avalonia 專案在它眼裡是「0 個 XAML 檔」—— 那句話跟「掃描根目錄打錯了」長得一樣,
  使用者沒辦法分辨。收進來之後走既有的 `DialectOf` 那條路：點名、不分析。
  **憲法第 2 條要分開的兩件事裡，「工具沒看到」也包括「工具沒去找」。**
  ⚠ `EnumerateFiltered` 收一組副檔名、走**一趟**。不要改成每種副檔名各走一趟再接起來：
  排序是在最後一次做的，分兩趟會得到兩段各自排好的清單，而「同名定義取第一個」跟著順序走。
- **`XamlScanner.ForeignDialects` 與 `--rules` 的框架一節是同一份。** 兩邊各寫一次的話，加一種
  方言就會變成「報告點得出名字、但問它支援什麼的人看不到」。`RulesTests` 走那張表的每一筆去問
  目錄，漏一個就紅。⚠ WinUI／UWP 不在那張表裡（它跟 WPF 共用預設命名空間 URI，靠 `using:` 對
  `clr-namespace:` 的記號分，沒記號的還要看鄰居），但目錄照樣要提它 —— 另外一條測試釘著。
- **MAUI 是明文不做，寫在 README 與 `--rules` 裡。** 理由是可查核的事實而不是「太難」：
  `LineHeight` 在 Android 只影響換行的文字、Windows 連單行也算；`FontSize` 可以是 `OnPlatform`；
  `FontAutoScalingEnabled` 讓系統字級在執行期改變它。「這段字放得下嗎」在那裡沒有單一答案。
  測試釘著 `FontAutoScalingEnabled` 這個字樣，免得理由被縮成一句「不支援」。
- 本機沒有 `jq`（**不要為此下載執行檔**）；CI 有。本機要斷言就用 `node`。
- 專案裡有 `.claude/worktrees/` 的副本，掃描一定要排除點開頭的目錄，否則重複計算三倍。

---

## 「幾乎都不是 WPF」也是不可信

exit 3 的門以前只擋「**一個** WPF 檔都沒有」。⚠ 那是個懸崖：差一個檔就不開火。
`avalonia` 這個語料專案踩到了 —— 591 個檔裡 588 個是 Avalonia，剩下 3 個是
`tests/BuildTests/BuildTests.WpfHybrid/` 底下真的 WPF 測試檔。工具在那 3 個檔裡量到
1 個字串、`resolution` 100%、**exit 0**。

⚠ **`--min-coverage` 看不到這件事**，這是重點：不是 WPF 的檔連掃都沒掃，
所以它們對 `Resolution` 的分子跟分母**都是零**。一個 99% 是別的框架的 repo，
只要剩下那 1% 量得出來，`Resolution` 就是 100%。
`Resolution` 問「掃到的東西裡算得出來的有多少」，這裡要問的是
「掃到的東西佔專案的多少」—— 得另外算（`BudgetSummary.AnalysedShare`）。

線畫在 **10%**（`CommonOptions.MinAnalysedShare`），**不給旗標調**：要擋的是
「拿錯工具了」，那不是專案改一個數字就該放行的事。真的只想看 WPF 那一塊，
把路徑指到那個子目錄或用 `--exclude`，分母就跟著縮小。

⚠ 10 是實查選的，不是猜的（2026-12-16，這裡 55 個語料專案 ＋ XamlA11y 的 55 個）：

| 線畫在哪 | 命中 | 其中本來是 exit 0、會翻成 3 的 |
|---|---|---|
| 外來 100%（舊行為） | 8 | 0 |
| 外來 ≥ 90%（現在） | 9 | **1**（`avalonia`） |
| 外來 ≥ 80% | 11 | 3（多了 `powertoys`、`scottplot`） |
| 外來 ≥ 60% | 13 | 5（多了 `livecharts2`、`netsparkle`） |

80% 以下擋到的是**真的混用、WPF 那半邊答得出來**的專案（`netsparkle` 有 29 個量到的位置），
而永遠開火的閘門會被關掉。

⚠ **XamlA11y 有同一個常數**（`Trust.MinAnalysedShare`），值要一樣。那邊原本的訊息是
「`none of the N XAML file(s) is WPF`」，而 `avalonia` 有 3 個是 —— 那句話本身就說錯了，
現在兩支都改成講實際比例。同一個 repo 在兩支工具上要得到同一種答案，這是使用者定的規矩
（四支支援的都要站在同一個位子）。

## 高度：判到哪裡、為什麼不再往下

**靜態入口判得了**「文字上面**最近**的那個宣告上界裝不裝得下換行後的行數」
（`FitKind.VerticalClip`，Fail）。上界由 `HeightResolver` 從文字所在的元素往上走找出來：
元素自己的 `Height`／`MaxHeight`、祖先的，或固定高度的 `Grid` 列。
行高公式 2026-12-10 才第一次驗過，三支字型逐位元組相同（`LayoutOracle --vertical`）。

**量測入口判不了垂直**，而且 2026-12-10 起它**不再假裝判得了**（坑 185）：換行的字走
`UnverifiedHeight`，計數、不擋門。

### 走祖先那一段，四個不要「修正」的決定（全部實量）

量的方法是 `LayoutOracle --vertical`（20 案 0 WRONG）；跨平台那一半由 `HeightResolverTests` 守
（26 條）—— oracle 只在 Windows 上跑、而且不在方案裡，所以 Linux／macOS 的 CI 上守這條路的只有它。

1. ⚠ **最近的那一個上界說了算，不是最緊的那一個。** 固定 40 的列裡放 `Border Height="200"`，
   裡面文字的 `ActualHeight` 是 **200**。那顆 Border 自己溢出了那一列，但那是版面的事，
   不是「文字放不下它自己的框」—— 取最緊的話這一案會報出一筆螢幕上不存在的裁切，**假紅燈**。
2. ⚠ **`ScrollViewer` 的垂直捲軸預設會捲，`Hidden` 也照樣捲，只有明寫 `Disabled` 才不捲。**
   **水平那一側剛好相反**（預設 `Disabled`，要明寫 `Auto`／`Visible` 才算），所以
   `WidthResolver.HorizontalScroll` 那一段**不能照抄過來** —— 抄了會把一整片可捲的位置報成裁切。
3. ⚠ **清單的高度從來不是項目內文字的上界**，連明寫 `ScrollViewer.VerticalScrollBarVisibility="Disabled"`
   也一樣（實量：`ListBox Height="40"` 加 Disabled，項目裡文字的 `ActualHeight` 照舊是 121.92）。
   它只決定看得到幾個項目。**這跟寬度那一側不同**（那邊 Disabled 之後清單寬度就是硬上界），不要去「對齊」。
4. ⚠ **可捲的祖先要在「文字與上界之間」才算數**，不是「鏈上任何地方有一個」。
   `ScrollViewer` 裡面放固定 40 的列，那一列**還是 40**（視埠 300、ScrollableHeight 0），
   文字照樣溢出去蓋到下一列。反過來（列裡面放 `ScrollViewer`）才是捲得到。

**刻意不當上界的，以及為什麼**：

- **視窗自己的 `Height`** —— 視窗可以被拉大，宣告的是初始大小。**這是刻意漏看、不是看不到**：
  實量 `Window Height="60"` 時文字真的溢出了（`DesiredSize` 22.4）。寬度那一側對同一件事的
  答案是做成 opt-in 的 `assumeWindowMinWidth`、預設關，這裡照那個先例 —— 拿它當上界的話，
  每一段長一點的說明文字都會變成 fail。
- **`Auto` 列**（會長高 → 不是上界，繼續往上走）。
- **`*` 列與 `SharedSizeGroup` 列**（停下來、不往上走：往上會撿到 Grid 自己的 `Height`，
  而那是**整個** Grid 的高度，拿它當一列的預算會算得太大）。
- **`Padding`／`BorderThickness` 與同一疊前面的兄弟沒有扣** —— 兩個都讓預算算得比實際**大**，
  也就是**少報**（憲法容忍漏看、不容忍謊報）。但報出來那一筆的數字會偏寬鬆，所以**報告一定要講**。

### 語料實測（2026-12-15，借 XamlA11y 的 49 個公開專案）

⚠ **這一節的數字是借跑的。** 0.14 之後這個 repo 有自己的語料（`docs/corpus.tsv` 的 55 個專案、
`scripts/corpus-*`），見「動過規則就要跑語料」。借跑不算守門（坑 188、189）。

| 上界來自 | 筆數 |
|---|---|
| 元素自己的 `Height`／`MaxHeight` | 37 |
| **祖先宣告的 `Height`／`MaxHeight`** | **258** |
| **固定高度的 `Grid` 列** | **42** |
| 走到可捲的祖先 → 沒有上界（報出去就是假警報） | **983** |
| 一路到頂都沒有上界 | 3589 |
| 換行位置合計 | 4909 |

⚠ **原文語言下 finding 一筆都沒變**，而那**不是**這條路是死碼的意思（1.8 那種訊號）：
上面那 300 個位置真的拿到了上界，只是英文原文放得下那些框 —— 而這支工具是給**翻譯之後**用的。
`--pseudo` 模擬膨脹時 wpfsamples 的 `Graphics/Vector/MainWindow.xaml:106` 從 `reflow`
升成 `vertical-clip`，逐行對過原始碼：那個 `TextBlock` 在 `Height="20"` 的 Grid 列裡、
自己沒宣告高度、中間沒有可捲的祖先。**要確認一條路有沒有被跑到，就去數它**（`HeightBound` 的來源），
不要看 finding 有沒有變。

### 還缺的那一件（上游的工作，這個 repo 改不了）

**共用格式的「可見高度」已經有了**（`text.availableHeight`，上游 #19，選填）—— 量測入口要判垂直
就缺它。但**兩支產出端（`uiaoracle` 與 `CorpusRender`）都還沒寫它**，所以今天沒有任何一份紀錄帶著它，
量測入口照舊走 `UnverifiedHeight`。欄位有了不等於有資料。


## 第二個入口的共同寫法是**旗標**

```bash
xamlfit --screen <f> --expect-fingerprint <f> --expectations <f>   # 四支同一個寫法
xamlfit screen --screen <f> …                                      # 0.13 就有的，留著當別名
```

**為什麼是旗標而不是子指令**：XamlContrast 與 XamlKeys 的第一個位置參數是掃描根，裸的
`screen` 關鍵字會跟專案裡同名的資料夾撞，而命令列語法是 XamlContrast 1.x 的凍結面 ——
它永遠加不了子指令。以 `-` 開頭的字則永遠不可能是子指令名，所以旗標是唯一四支都容得下
的形狀。（跟 `--rules` 同一個推理。）

⚠ `ScreenCommand` 的錯誤訊息會回**使用者打過的那個字**（`screen` 或 `--screen`，看
`args[0]`）。對一個沒打過 `screen` 的人說「screen needs --expectations」，他會去找那個
子指令在哪裡拼錯了。

## 驗收怎麼跑

```bash
dotnet test XamlFit.slnx -c Release          # 1,340 個單元測試（本機沒有 jq、建不了符號連結時各略過 1 個）（改到語言相關的程式時，再用 DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 跑一次）
dotnet format XamlFit.slnx --verify-no-changes   # CI 的一關，不過直接紅（見下面「dotnet format 是 CI 的一關」）
bash scripts/verify-demo.sh                  # 示範專案：預期 exit 1 + 五種判定各一個
bash scripts/verify-budget.sh                # budget 不擋門 + 每列都有具名 status
bash scripts/verify-cli.sh                   # 143 條 CLI 路徑的退出碼
bash scripts/verify-readme-facts.sh          # README 的 Action 範例釘的版本 = CHANGELOG 最新版（--update 重貼）
AVALONIA_TELEMETRY_OPTOUT=1 dotnet run -c Release --project prototype/AvaloniaOracle -- --layout   # 61 案 vs 真的 Avalonia（三個平台都跑得起來）；有 OVER 或 wrong 就要修。AVALONIA_ORACLE_THEME=fluent|simple|semi 三套各跑一次（2026-12-23：59／59／58 一致、0 OVER）；換主題的內距表用 --chrome-json 重產，Semi 要加 AVALONIA_ORACLE_UNION_KEYS（坑 203）
dotnet build -c Release prototype/AvaloniaDesktop && prototype/AvaloniaDesktop/bin/Release/net10.0/fitdesktop <out> [--no-inter] && node prototype/AvaloniaDesktop/compare.cjs <out>/chrome.json   # 同一張外框表改在真的桌面視窗量（不是 headless），會一直開關視窗；只用 Fluent（坑 214）
XF_METRICS=<含 Segoe UI 的度量檔> prototype/WinUiOracle/bin/Release/net10.0-windows10.0.19041.0/win-x64/winuioracle.exe --layout <out.txt>   # 78 案 vs 真的 WinUI 3（2026-12-23：75 一致、3 偏保守、0 OVER）（Windows only；先 dotnet build -c Release，坑 199）；有 OVER 或 WRONG 就要修。--chrome-json <out> 重產 src/XamlFit.Core/winui-chrome.json
XF_METRICS=<同上> UWP_ORACLE_TABLE=<表> [UWP_ORACLE_WINUI2=<Microsoft.UI.Xaml.2.x 框架資料夾> UWP_ORACLE_VCLIBS=<VCLibs 框架資料夾>] prototype/UwpOracle/bin/Release/net10.0-windows10.0.19041.0/win-x64/uwporacle.exe --layout <out.txt>   # 同一組 78 案 vs 真的 Windows.UI.Xaml（Windows only；XAML Island，不封裝、不用開發人員模式）。不設 WINUI2 是系統樣式；三張表各跑一次（2026-12-23：各 75／3／0 OVER）。--chrome-json 重產 uwp-*.json，--env 印字型與 Button 內距（坑 205）
dotnet run -c Release --project prototype/LayoutOracle   # 285 案 vs 真的 WPF 視窗（--check 用檢查模式的排法再跑一次；--wrap 比換行的行數；--vertical 比高度；--popups 量快顯的內距）（Windows）；有高估就回 1
```

### 動過規則就要跑語料（0.14 之後加的，還沒發版）

```bash
bash scripts/corpus-fetch.sh                      # 55 個公開專案，commit 釘在 docs/corpus.tsv
bash scripts/corpus-run.sh <輸出目錄>             # 每個專案一份 JSON（跑 budget，合成度量）
node scripts/corpus-freeze.mjs <輸出目錄>         # 先比對：0 一樣、1 有漂移、2 跑不起來
node scripts/corpus-freeze.mjs <輸出目錄> --update # 看過漂移、確定是這一版該有的，才重貼
```

**順序不能反** —— 先重貼就沒有東西可以比了。凍兩張表：

| 檔 | 一列是什麼 | 擋什麼 |
|---|---|---|
| `docs/corpus.tsv` | 一個專案：檔數、解析失敗、六種文字位置的分類、退出碼 | 分類整批搬家、退出碼變了 |
| `docs/corpus-reasons.tsv` | 一種「卡住」的理由：幾個位置、幾個專案 | **兩種理由一增一減、總數不變** |

⚠ **為什麼要第二張**：第一張只有「卡住幾個位置」一個數字，而理由有兩百多種。
等量對調的時候第一張會照實說「沒有漂移」，而那正好是「工具沒看到」那一半被改掉的樣子。

⚠ **度量是合成的，判定不在表上。** `samples/corpus/xamlfit.fonts.json` 是
`prototype/DemoMetrics --corpus` 產的：示範字型的寬度，掛在語料實際寫的家族名下面。
像素是編的，所以像素與 finding 一筆都沒凍 —— 凍它只會凍出一個看起來很精確的謊。
它守「分析有沒有變」，守不到跟真字型綁在一起的那一層（字距、阿拉伯文與印度系叢集、
合成粗體的 0.02 em、Display 模式的 hdmx），那一層靠單元測試與 `prototype/WpfOracle`。

⚠ **CI 跑不了這一段**（要 55 個 clone 跟網路），所以它只能擋在 `RELEASING.md` 上 ——
漏跑不會有任何紅燈，只會讓版控裡的數字停在舊的。

## `dotnet format` 是 CI 的一關（2026-12-10 起）

**送 PR 前跑一次 `dotnet format XamlFit.slnx`**，不然會為了縮排來回一趟。XamlContrast 從一開始
就有這個 job，另外三支沒有，於是風格一路漂 —— 這一關是把四支拉到同一個位子。

⚠ 它守的是**既有一致的排版**：縮排、空白，以及**初始化一行一個元素**。主觀的風格規則
（`var`、大括號、this 限定）在 `.editorconfig` 裡留 suggestion，刻意不強制改寫。

⚠ **一行塞多個元素的查表會被攤開成一行一個。** 補這一關的時候真的攤了幾張
（最明顯的是對照表那一類），讀起來比原本鬆 —— 那是這一關的代價，不是誰寫錯了。
XamlContrast 早就是這個樣子（實查：它一個一行多元素的初始化都沒有），所以攤開才叫對齊。
⚠ 想把那種表留成一行的話，`.editorconfig` 裡**沒有**關得掉它的那一格（實測加了沒用）。
要留就得整個不要這一關，而那就是回到風格繼續漂。

**來源語言自我檢驗**（沒有腳本，手動跑）：對一個已經出貨的 App 跑
`xamlfit check <root> --source-only`。寫死的文字理應都裝得下 —— 報出溢出就先懷疑工具。
M6 裡它兩次不是零，兩次都是工具錯。

`prototype/` 底下九個是**拋棄式**工具，不要從裡面複製程式碼：

- `LayoutOracle` —— **版面語意的真值**：同一段 XAML 給真的 WPF 視窗（顯示在螢幕外）與解析器，逐案比對。
  `-- --wrap` 比換行的行數（寬度比對看不出「換行有沒有發生」），`-- --defaults` 印佈景預設的 Padding／Border，`-- --text` 印快速鍵、模擬粗體、Display 模式的實測，
  `-- --vertical` 比垂直那一側（行高公式、WPF 怎麼處理放不下的高度、**走祖先拿到的上界對不對** —— 20 案，`VerticalClip` 整條路靠它），
  `-- --fallback` 印補字與看不見的字，`-- --probe "家族|字重|Italic" 字級 "文字"` 印整句與逐字的寬度、
  主字型缺哪些字、哪支已安裝的字型寬度完全一樣（找 WPF 實際拿來補字的字面）（Windows only）
- `CorpusRender` —— **真實專案的真值**：把專案的 XAML 連同它的 `App.xaml` 合併字典、來源與各語言字串載進真的 WPF，
  量每段文字需要多寬、看得見多寬，輸出 CSV。輸入是一份 JSON 規格（`root`、`app`、`source`、`cultures`、`window`、
  `lines`、`replace`、`output`）；跟工具的判斷逐筆比對的腳本不在 repo 裡（它要語料）。畫不出下拉選單的內容與資料範本（Windows only）。
  **也是共用畫面格式的第二支產出端**（`ScreenOut.cs`，規格加 `screen` 指定輸出路徑、`screenCulture` 指定哪個語言，預設來源語言）：
  `clipped` 從真的畫出來的 glyph 判，不從寬度推論（XamlA11y 坑 86）。XamlAudit 的 1.8 要第二支產出端的理由是「只有一個產出端的格式會長成
  那個產出端的形狀」—— 做這件事查出來的四件事就是 177～180。
  **容差也是靠這兩支加三個真 App 校準的**（`docs/校準紀錄.md`，坑 183）
- `ThemeChrome` —— 量控制項函式庫的佈景：`themechrome mahapps|md2|md3|handycontrol|wpfui out.json`，再用 `node prototype/ThemeChrome/combine.js <輸出目錄> data/theme-chrome.json`
  合成（之後複製到 `src/XamlFit.Core/`）。套件版本寫在它的 csproj；換版本要重量。LayoutOracle `-- --theme mahapps|md2|md3|handycontrol|wpfui`（可加 `--check`）拿真的視窗驗（Windows only）
- `TitleBar` —— Windows 11 標題列的實量（PowerShell，不是專案）：`titlebar.ps1` 量每種 WindowStyle／ResizeMode 的標題損失與標題字型，`titletext.ps1` 比畫出來的字跟 Segoe UI 的線性寬度；`results-*.txt` 是 2026-11-19 四種縮放的結果。要加 Windows 10 或 200% 就照樣跑（Windows only）
- `DpiProbe` —— 各縮放比例下的視窗邊框與捲軸寬度（`AdjustWindowRectExForDpi`、`GetSystemMetricsForDpi`）。
  內距表裡的 16／20／17.5 就是從這裡確認的（Windows only）

- `M0Survey` —— 可量測比例調查（已修過五個 bug，結論在 `docs/`）
- `WpfOracle` —— 拿 WPF 的 `FormattedText` 當真值驗量測（Windows only）。`-- --scripts <度量檔> <strings.json>` 對照希伯來文、阿拉伯文、波斯文、泰文、印度系文字、寮文、高棉文、藏文、緬甸文（strings.json：鍵是語言，km／lo／bo／my 用 Leelawadee UI／Microsoft Himalaya／Myanmar Text；`{"ar": [...], ...}`；`XF_SCRIPT_FONTS` 換字型、`XF_SCRIPT_SET="dz=dz-BT/Microsoft Himalaya;ps=ps-AF/Segoe UI"` 加別的語言（文化／字型）、`XF_SCRIPT_DUMP="ar/Segoe UI"` 加 `XF_SCRIPT_ALL=1` 逐句印、`XF_SCRIPT_LTR=1` 用左到右排）。`-- --display <out.tsv>` 存 Display 模式的寬度（10 支字型 × 11 個字級 × 5 種縮放；`XF_DISPLAY_FAMILIES="Microsoft JhengHei,MingLiU"` 換一組字型），`-- --display-check <度量檔> <tsv>` 拿工具的量法比（度量檔要用 `fonts export --hinted` 匯出才每組都量得到），`-- --display-gdi <tsv>` 拿 GDI 的 hinting 寬度比（`XF_GDI_NARROW=1` 印偏窄的）；
`-- --glyphs <字型> <語言> <文字或碼位…>` 印 WPF 實際排出的字形編號與寬度（跟匯出時 `XAMLFIT_INDIC_TRACE` 印的比），`-- --mong-attr <度量檔> <strings.json>` 把 WPF 的字形照 ClusterMap 分給字、跟蒙古文表比、列出多算最多的鍵；`-- --char-display <家族> <字重> <字…>` 印 Display 模式下每個字在 8～24 px 的寬度；主程式設 `XF_TEXT_FACES="Segoe UI Variable Text:300,400;…"` 換一組字面，`--display` 設 `XF_DISPLAY_WEIGHTS="300,350,400,600,700"` 量可變字型的每個實例；`-- --indic <strings.json>` 比「整個字」與「叢集相加」，`-- --indic-gen <out.json>` 從 IndicClusters 的定義產生每種文字的測試字串（餵給 `--scripts`；`XF_GEN_SEED` 換一組，調完規則一定要換一組驗）。`--indic-gen` 加 `XF_GEN_EXHAUSTIVE=1` 窮舉（每個連寫 × 每種形式、每個不帶符號的三子音連寫、2 萬個帶符號的；含高棉文；一種文字 10～80 萬句，跑一次約 20 秒）。`node prototype/WpfOracle/gen-mong.js <out.json> [種子]` 產生蒙古文的字與句子（匯出時的自我檢查用另一種產生方式；匯出時設 `XAMLFIT_MONGOLIAN_WHY="碼位,形狀;…"` 印出把這些鍵撐到最大的上下文、`XAMLFIT_DEBUG=1` 印自我檢查拼窄的字數）；`node prototype/WpfOracle/gen-sea.js <out.json> [種子]` 依音節結構產生緬甸文、高棉文、藏文、寮文各 3,000 個字（固定亂數種子；語料裡沒有這幾種語言）。`fonts export` 時設 `XAMLFIT_DEBUG=1` 會印出讀不了的字型檔與例外（平常一個資料夾裡有壞字型是常態，靜靜跳過）。匯出時的阿拉伯文自我檢查：`XAMLFIT_ARABIC_SELFCHECK=1 xamlfit fonts export …` 印每個語言系統拼窄的字數與移掉的字母
- `ChromeGen` —— 量控制項內距表（Windows only）
- `DemoMetrics` —— 產生示範用的合成字型度量（跨平台）
- `GridOracle` —— 早期的 Grid 欄寬對照。⚠ 它量的是根元素而不是 Show 過的視窗，
  而且 ItemsControl 那兩案的預期值是照舊語意寫的；新的案例都加在 `LayoutOracle`

`ChromeGen` 與 `DemoMetrics` 的產出要 commit；另外兩個只產生文件。
