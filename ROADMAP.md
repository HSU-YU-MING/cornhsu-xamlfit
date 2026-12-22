# Roadmap

規劃書（`XamlFit專案規畫書.md`）是完整版；這份是對外的摘要。

## 0.1.0（首發）

- [x] M0 可量測比例調查 —— 結論在 `docs/M0-可量測比例調查.md`（⚠ 那份的數字是實作前的估計，
      引擎實際的數字以 `docs/M6-全面重讀.md` 為準）
- [x] M1 字型度量讀取器 + `fonts export`
- [x] M2 版面解析 + 控制項內距表 + 樣式解析
- [x] M3 `budget` 模式
- [x] M4 `check` 模式
- [x] M5 repo 骨架、CI、示範專案的計數斷言
- [x] M6 全面重讀：把「高估可用寬度」的洞補掉、拿真的 WPF 視窗逐案對照
- [x] GitHub repo 公開（2026-11-14），CI 在 Linux 與 Windows 上通過
- [x] Trusted Publishing 政策、推 tag 發 0.1.0（2026-11-17 上架）

~~**發版前必辦**：在 Linux 上實際執行一次~~ —— 2026-11-14 推上 GitHub 後 CI 第一次就在 Ubuntu 上全部通過（一般與 globalization-invariant 模式）。

### M6 一併做掉的（原本排在 0.x 與 1.x+）

這幾條以前列在「之後再說」，M6 做完了，首發就有：

- **佈景套件的內距表。** MahApps、MaterialDesign 2／3、HandyControl、WPF-UI 的控制項內距與捲軸寬度
  已經量好附在工具裡（`data/theme-chrome.json`，量法見 `prototype/ThemeChrome`，
  用 `LayoutOracle -- --theme` 拿真的視窗驗）。套件版本換了要重量。
  還沒量過的佈景底下，同一個範圍裡的標準控制項一律維持「不知道」。
- **收成 `Width="0"` 的面板。** 同檔 Storyboard 的 `DoubleAnimation` 取最小的非 0 字面值；
  `To` 不是字面值的維持不知道。
- **GPOS 字距調整。** 依 WPF 的文字段與元素語言套（不是把所有 lookup 取聯集）。
- **複雜文字系統。** 希伯來文、阿拉伯文、波斯文、泰文、印度系（天城體／孟加拉／古木基／古吉拉特／
  奧里亞／坦米爾／泰盧固／卡納達／馬拉雅拉姆／僧伽羅）、寮文、高棉文、藏文、緬甸文、蒙古文。
  每一種都拿 WPF 的 `FormattedText` 逐句對照過，窮舉驗收。
- **`TextFormattingMode="Display"`。** hinting 寬度（hdmx 加 GDI 補值），可變字型另外處理。

## 0.x（介面凍結前）

依「卡住的位置數」排序，數字來自公開語料的實跑：

1. ~~**清單控制項的自訂範本**（ListBox／ListView／ItemsControl）~~ ✅ 0.7.0：內距照範本裡的 ItemsPresenter 算，
   捲軸照清單自己的 ScrollViewer.* 設定（LayoutOracle 10 案，0 高估）。TreeView、DataGrid 的範本照舊不讀。

2. ~~**標題放在巢狀控制項裡的範本**（Expander 的標題在 ToggleButton 裡）~~ ✅ 0.8.0 查證：其實已經算得出來
   （LayoutOracle 加 3 案全部一致）。真正卡住的是 ExpandDirection 左右 —— 0.8.0 照 WPF 預設範本實量的規則算
   （那一欄 = max(標題寬, 19) + 2 + 左右 Padding）；專案範本與外部佈景的左右標題照舊量不到。

3. ~~**沒掃描的文字屬性**：`ToolTip`、`Title`、浮水印／提示的附加屬性~~ ✅ 0.7.0：ToolTip（系統字型、popupMaxWidth）、
   浮水印（MahApps／MaterialDesign／WPF-UI 在真的視窗裡量過的組合，其他列出來但量不到）、
   視窗標題（drawn-by-windows，不進可解析率的分母）。
   （`Hyperlink`／`Span` 裡的文字 M6 已經會掃了：那三層包裝不改字寬，當成裡面的 `Run` 本身。）

4. ~~**合併圖**~~ **不做**（2026-11-19 實查）：ScreenToGif、Playnite、QuillNest、Cornea、Kindling 沒有任何位置
   卡在「同名定義互相矛盾」。而 Playnite 在執行期從資料夾載入佈景字典 ——「沒被合併的檔案」不代表沒用到，
   照合併圖把它們丟掉，會把「不知道」變成「沒設定」。有語料證明卡住了再談。

5. ~~**標題列的建模。**~~ ✅ 0.9.0（宣告 `windowTitleBar: "windows11"` 才開；Windows 10 與 200% 沒量過）。原本的筆記： 視窗標題的可用寬度 = 視窗寬 − 圖示 − 標題列按鈕，系統的標題字型。
   要在各 Windows 版本、縮放、WindowStyle／ResizeMode 組合下實量（DpiProbe 的 DWMWA_CAPTION_BUTTON_BOUNDS）才開。
   2026-11-19 在一台 Windows 11、125% 的機器上量過（PrintWindow 前後兩張比對標題像素）：
   可見寬 = Width − 12.8；標題從可見左緣 29.6 DIP 開始（ToolWindow 8.8）；標題列按鈕 CanResize／CanMinimize 148 DIP、
   NoResize 與 ToolWindow 49.6；刪節號後的字停在按鈕前 1.6～4 DIP；系統標題字型這台是 Microsoft JhengHei UI 12。
   按鈕一顆 49.3 DIP、不是名義上的 46：DIP 值跟著縮放變，只量一種縮放的模型可能在別的縮放高估 —— 所以還沒開。

6. ~~**Avalonia（`.axaml`）。**~~ ✅ 下一版（還沒發版）：宣告 `avalonia.defaultFontFamily` 才量，FluentTheme 以外的主題、
   會改寬度的選擇器樣式與 ControlTheme 一律量不到（主題以 App.axaml 的資料夾為範圍）。還沒做的在下面「還沒解的」。
   原本的筆記：原本列在「明確不做」，2026-12-22 改排進來：四件套的規矩是**四支支援的框架站在同一個位子**，
   XamlContrast（1.x，PR #82）與 XamlKeys 已經讀 Avalonia，這一支不能是那個例外。WinUI 與 MAUI 照舊不做（理由見下）。
   真值的量尺在 `prototype/AvaloniaOracle`（Avalonia 12.2.2 的 headless 平台＋Skia，**不用螢幕、三個平台都跑得起來**）。
   第一次量的結果（Windows 11）：
   - **字寬可以移植**：沒寫字型的字在 Fluent 主題下是 `fonts:Inter#Inter, $Default`、14 號。有內嵌 Inter 時，
     XamlFit 用 Inter 的度量算出來的寬，**無條件進位到整數**之後跟 Avalonia 排出來的 28 組（4 種字級 × 7 段字）全部一樣 ——
     Avalonia 的版面預設 `UseLayoutRounding`，字寬往上取整數像素（WPF 沒有這一步）。Inter 是 OFL，度量可以進 repo。
   - **有內嵌 Inter 的答案跟平台無關（實測）**：GitHub 的 Windows、Ubuntu 24.04 arm64、Ubuntu 26.04 x64、macOS 15 Intel 四台跑出來
     逐字相同（字寬 28 組、內距表、行高）。
   - **沒內嵌 Inter 就落到平台的字型**（`FontManager.DefaultFontFamily`）：Windows 是 Segoe UI、Ubuntu 是 DejaVu Sans、macOS 是 Helvetica。
     「Hello」14 號分別是 33／36／32 px（Inter 34），Button 的高分別是 32／30／27。這一半跟 MAUI 是同一個問題，
     **宣告了平台才量**，沒宣告就是量不到。⚠ Ubuntu 那台是 GitHub 的 runner；桌面版 Linux 的預設字型跟著 fontconfig 走，不一定是 DejaVu。
   - **控制項外框的寬度跟字型無關**：同一個控制項在三支字型下多出的寬度一樣（Button 都是 18），只有高度跟著字型變。
   - **控制項的預設內距跟 WPF 不同**，例如 Button `8,5,8,6`＋邊框 1（WPF 是 `1`＋`1`）、TabItem 的字是 **24 號**、
     CheckBox 前面 20 px 的方框加 8 px 間距。整張表是對照程式的第 2 段，要寫進一份 Avalonia 的 chrome 表（跟 WPF 那份分開）。
   還沒解的，**依危險程度排**：
   1. ~~**選擇器樣式與 `ControlTheme`。**~~ ✅ 讀不懂就量不到（只看選擇器的最後一段；類別、名稱、`/template/`、`^` 巢狀；
      白名單外的屬性一律當成會改寬度）。**還沒做的是「讀懂」**：把樣式設的 FontSize／Padding 套上去，量到的會多很多。
   2. **第三方主題**（Semi、SukiUI、Ursa…）的控制項外框，跟 WPF 那邊的外部佈景同一套處理：宣告了、量過了才算。
      13 個語料專案裡大部分的 Avalonia 文字卡在這一條。
   3. 125%～200% 縮放、`using:` 放進去的 UserControl、ComboBox／Expander／TabControl 等還沒建模的控制項。

**不打算做的**：`SharedSizeGroup`（欄寬由整個 scope 的其他 Grid 共同決定）、
Auto 欄裡的跨欄子元素（WPF 的分攤規則複雜，算錯會連帶弄錯星號分配）、
`DataGrid` 的儲存格（寬度來自 DataGridColumn 自己的尺寸系統）。

其他：

- ~~`action.yml` 的實測~~ ✅ CI 的 `action`（Linux）與 `action-windows`（含 export-fonts）job 真的跑 Action
- 中日韓系統預設字型的實機確認（現在只有繁中量過）
- WPF 預設 TabControl 範本的選取標籤（用負邊距放大）沒建模，維持不知道

## 1.x+（已知的近似，有理由再動）

這些現在的行為都偏向「量不到」而不是「算錯」，所以不急：

- **Nastaliq（烏都文的排版字型）。** 匯出引擎不做草寫連接（GPOS `curs`），而且手邊沒有 Nastaliq 字型可以對照。
  現在的做法是對「草寫連接的錨點大多不在字的邊上」的字型整個不匯出阿拉伯文 —— 那些字就量不到。
  拿到字型要先用 `WpfOracle --scripts` 對照過才開。
- **匯出引擎不是完整的排版引擎。** 不處理特性遮罩、不做 reph 與前置母音的最終重排，
  改用「幾種排法都算、取寬的」。每加一種文字都要先對照，**偏窄超過 0.25% 就不開**。
- **可變字型在 Display 模式下的字距進位**找不到規則，現在往零取整（偏寬的那一邊）。
  沒有 hdmx 也叫不到 GDI 寬度的字級一律量不到。

## 明確不做

- **把 App 跑起來。** 那是所有競品在做的事，也是本工具存在的理由。
  ⚠ `xamlfit screen` 讀的是**別人**跑出來的量測。界線在誰去跑，不在資料從哪來：
  這支工具自己不啟動、不驅動、不注入任何 App，加了那個入口也一樣。
- **自動修版面。** 寬度要放到哪裡是設計決定，工具只報不改。
- **MAUI。** 同一份 XAML 在各平台量出來不一樣，「放得下嗎」沒有單一答案。（Avalonia 原本也在這一條，2026-12-22 移到上面 0.x 第 6 項；
  WinUI 也是，2026-12-22 做了 WinUI 3：`prototype/WinUiOracle` 對照真的 WinUI 3 視窗，專案檔引用 Windows App SDK 才量，
  UWP 照舊點名不分析 —— 內距跟 WinUI 3 不同、沒量過。還沒做的：.resw 不讀、沒對照的控制項〔ComboBox、NavigationView、Expander、
  ContentPresenter⋯〕、WinUI 自己的具名樣式、DirectWrite 的字型後備、100% 以外的縮放。）
  ⚠ **`xamlfit screen` 不是 Avalonia 支援，即使那份畫面資料是一個 Avalonia App 匯出的。**
  它判的是「這段字需要多寬、它的框多寬」，而那兩個數字是匯出端在它自己的平台上量的；
  這支工具重算寬度用的是 WPF 的字型後備與 Display 模式規則（坑 49、93、119）。
  （0.x 第 6 項做完之後，`check` 與 `budget` 讀得懂宣告過的 Avalonia 專案，但 `screen` 照舊不是：它重算寬度的規則是 WPF 的。）
  有人拿它判 Avalonia 匯出的資料時，對帳那一關會替我們說話：重算不出來就是 `unverified-fit`，
  不會變成一句「掃過了，沒問題」。
- **npm 包裝。** 使用者是 .NET 開發者，人人都有 dotnet。

## 與家族其他兩支的關係

`XamlContrast`（對比度）、`XamlKeys`（資源鍵）、`XamlFit`（版面容納）
共用的是**慣例與知識**，不是程式碼：退出碼心智模型、baseline 形狀、`x:Key` 解析的眉角。
刻意不共用引擎 —— 沒有消費者的公開 API 只是提前凍結自己的重構自由。

⚠ 一條從 XamlContrast 抄來、在這裡被推翻的慣例：**「控制項名稱一律後綴比對」**。
拿來判斷「它是不是分頁標籤、是不是清單」沒問題；拿來**套內距的數字**是錯的 ——
`ui:Button` 的範本跟 WPF 的 `Button` 沒有關係。
