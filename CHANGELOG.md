# Changelog

All notable changes to this project are documented here.
This project follows [Semantic Versioning](https://semver.org/).

## [0.20.0] - 2026-12-28

### Fixed
- **`xamlfit screen` 重算寬度時照 `resolvedFontRuns` 逐段換字型量。** 以前只用 `fontFamily` 量整段，由別支字型補上的符號
  （▾、⏮、🎵）一定對不上帳，整份回 exit 3。現在每一段用畫它的那支字型量；那支度量檔裡沒有就是量不到（不對帳，跟
  `fontFamily` 不在度量檔裡一樣），不是退回 `fontFamily` 量出一個錯的數字。段落長度加起來不是整個字串時退回舊量法。
- **字串裡寫明的換行（`continuation`）每一段都量、取最寬的。** 以前只量第一段，第一段不是最寬的時候一定對不上帳。
- **沒有字的控制項不再算進 `xamlfit screen` 的判定比例。** 色塊、滑桿、只有圖的控制項沒有 `text` 那一段，以前一律記成
  `no-text-section` 缺口、進分母，只有圖的畫面比例就掉下去。現在一份有量字的紀錄裡，沒有 `text` 的控制項另外數一行
  （`left out: N control(s) with no text`）；清單點名的、別的主題量到字的、整份紀錄都不量字的，照舊是缺口。
- 三件都是 ZeroCel 接進打包時回報的（2026-12-28）。只影響「對不對得上帳」，判違規的 0.5 DIP 沒變；
  以前對不上帳而 exit 3 的畫面，現在可能判得出結果（exit 0 或 1）。

## [0.19.0] - 2026-12-28

### Fixed
- **畫面資料的整數欄位寫成 `1.0`、`4e2` 不再讓 `xamlfit screen` 當掉。** 共用格式的 `integer` 收任何整數值的 JSON 數字，
  綱要照收，而讀的時候 `fontWeight`、`lineCount`、`resolvedFontRuns[].utf16Length` 用 `GetInt32`，對那種寫法丟例外 ——
  不在讀檔的錯誤處理裡，整支程式當掉、不是 exit 2。現在照值讀進來；只有下限的 `lineCount`、`utf16Length` 寫一個超出
  32 位元整數的數字（例如 `1e12`）是輸入錯誤、exit 2，不是截斷成別的數。

### 共用畫面格式
- 副本換成上游第 1.12 條那一版：`combination.platform` 多收 `linux`，控制項可以帶 `enabled`（量的時候停不停用）。
  這支工具讀到 `enabled` 就略過（名稱、字寬、資源查找跟能不能按無關），判定不變；沒有這兩樣的畫面資料結果完全相同。

### 文件
- THIRD-PARTY-NOTICES 補上 WinUI 與 UWP 四份內距表的來源：三份（WinUI 3、WinUI 2.7、2.8）量的樣式在微軟的
  microsoft-ui-xaml repo 以 MIT 公開原始碼；套件的授權條款沒有「不得公開量測結果」那一條。量 Windows 內建樣式的
  `uwp-chrome.json` 沒有公開原始碼，1.0 之前還要確認。都不是法律意見。

### Security
- **Action 的 Run check 不再讓 runner 替它進 `working-directory`。** 那一步以前寫 `working-directory:`，runner 在跑腳本**之前**
  就切進那個資料夾；查連結（符號連結、junction）的是前面的 Validate inputs，中間隔著安裝與匯出字型兩步。今天的順序擋得住
  （0.17.0 起經過 workspace 裡的連結、或資料夾不存在，都在安裝之前 exit 2），但「查」與「進」分在兩處，順序一搬動就變成先進、後查 ——
  連結指到網路分享時，Windows runner 在檢查之前就已經連出去、交出憑證。現在那一步從 workspace 開始跑，自己 `cd` 進 Validate inputs
  查過的同一條路（相對路徑從 workspace 算、`..` 交給作業系統解，跟查的時候一樣）。進不去時印 `::error` 註記、exit 2
  （之後幾步照「CLI exit 2、沒有報告」的路走，最後一步擋），不是讓 runner 把那一步弄失敗。判定與報告沒變。（XamlContrast 2.6.1 同一條）

## [0.18.0] - 2026-12-26

### Fixed
- **`--rules` 的 exit 3 還只寫「什麼都量不到，或可解析率低於下限」**：0.17.0 把 README 與 `--help` 的清單補齊了，
  這一份沒跟著改 —— 因為 XAML 幾乎不是 WPF、讀得進來的 XAML 檔太少、字串表讀不進來、一個可在地化的位置都沒有
  而 exit 3 的人，在 `--rules` 裡找不到原因。現在列出這幾種，並指向 `--help` 看每個指令的完整清單。判定沒變。
- **`--only` 不再讓「幾乎都不是 WPF」那道門失效。** 分子（不是 WPF 的檔）跟著 `--only` 縮、分母（掃過的檔）不縮：
  1 個 WPF ＋ 19 個 Avalonia 的專案，`--only` 點名那個 WPF 檔時算成 100%、exit 0。現在跟「解析失敗太多」那道門一樣
  照整個專案判（5%，exit 3）。（2026-12-26 攻擊面分析 F301）
- **重掃之後 `--only` 不再弄丟。** 某個語言的預設字型不同、`elementLanguage: "culture"`、同一排有共用資源字串的兄弟時，
  `check`／`budget` 會重掃整個專案，而重掃的結果沒有再套 `--only` —— `--only` 外面的 finding 與 `--sites` 的列照樣報出來，
  可能因此 exit 1。（F303）
- **`screen --tolerance` 只管對帳。** 以前同一個數字也是溢出、被切、比看得到的高度高的門檻：為了一個吵的匯出端調成 20，
  20 px 以內的溢出與高度超出全部通過，被切的變成不判的 `clipped-elsewhere`。現在違規一律照固定的 0.5 DIP 判（就是原本的預設值，
  坑 183：不放寬）。（F302）
- **`--source-only --pseudo`、`--write-baseline --baseline` 在讀設定檔之前就擋**（exit 2）。以前前者要掃完整個專案才說，
  兩者都在設定檔之後：一份壞掉的設定檔會先報錯、蓋過真正的用法錯誤。（F205）
- **`--exclude` 的資料夾真的不進去。** `--help` 與 README 一直這樣寫，程式卻是每個資料夾都走、只把路徑含那個片段的檔丟掉 ——
  掃出來的檔一模一樣，但排除的資料夾裡有讀不了的子資料夾、或檔案多到走很久，都照樣算在這一次頭上。
  現在相對路徑含那個片段的資料夾直接剪掉（測試比過：剪枝前後留下的檔逐一相同）。
- 文件：`resources --culture` 的說明補上「點名之後只比點名的語言」（README 本來就這樣寫，`--help` 沒有）；
  `docs/audit-2026-12-24-surface.md` 四處被 0.17.0 改掉的行為（`--source-only` 配 `--culture`、`--write-baseline` 的退出碼、
  `fonts export --out` 不建資料夾、`--family` 部分對到會點名）標明已過時。

### Security
- **git checkout 裡的設定檔不准把 `metrics`／`resx` 指到那個 checkout 外面**（exit 2，點名那個路徑）—— 根目錄旁邊自動找到的、
  用 `--config`（或 Action 的 `config` input）指名的都一樣，看的是檔案在哪，不是怎麼找到的。在 CI 上那份設定檔是 PR 的一部分：
  以前它可以寫 `"resx": ["/home/runner/別的地方"]`，那底下每一份 `.resx` 的鍵與字串就印進 log、JSON 報告與 PR 留言。
  留在 checkout 裡的 `../` 照收；設定檔往上找不到 `.git`（例如 workflow 自己寫在 `$RUNNER_TEMP` 的）就什麼都不擋；
  `--metrics`、`--resx` 是操作者自己給的，照收。（2026-12-26 攻擊面分析 F101；`--config` 那一半是提交後的安全審查補的）
- **命令列點名的輸入檔經過連結就不跟**（exit 2）：`--baseline`、`--config`、`--metrics`（含 `fonts list --metrics`，以及
  `fonts list` 在目前資料夾找到的 `xamlfit.fonts.json`）、`--screen`、`--expect-fingerprint`、`--expectations`，檔案本身或
  上面某一層是**掃描根、目前的資料夾或 git checkout 裡**的符號連結／junction 時。路徑是操作者給的，連結卻可能是 PR 放的：
  README 的 Action 範例讀的就是 commit 在 repo 裡的 baseline。連結整個在這三者外面（機器層級的掛載）照舊跟著走。
  `fonts list --metrics X` 也不再先去碰目前資料夾的度量檔。（F201–F204）

### Upgrading
- **commit 在 repo 裡的 `xamlfit.config.json` 把 `metrics` 或 `resx` 指到 checkout 外面的，從「照讀」變成 exit 2。**
  這是相容性的破壞：例如 monorepo 把共用的度量檔放在 checkout 的上一層、或設定檔寫了 runner 上的絕對路徑。
  用 `--config`（或 Action 的 `config` input）指名同一份設定檔也一樣 exit 2：檔案還在 checkout 裡，PR 照樣改得到它。
  改成在命令列給（`--metrics`、`--resx`，Action 是 `metrics`、`resx` input）—— 那些寫在 workflow 裡，是你自己的決定，不是 PR 的。
- **`--baseline`、`--config`、`--metrics` 與 `screen` 的三種輸入，經過 checkout（或目前資料夾、掃描根）裡的連結時從照讀變成 exit 2**：
  給實際的路徑。
- **`check`／`budget --only` 可能從 0 或 1 變成 3**：專案裡 WPF 不到 10% 時，點名哪個檔都一樣不可信。
  要看 WPF 那一塊，把掃描根指到那個子資料夾、或用 `--exclude` 排掉別的框架。
- **`check --only` 可能從 1 變成 0**（以前 `--only` 外面的 finding 在重掃之後被報出來）；`budget --sites` 只剩 `--only` 裡的列。
- **`screen --tolerance` 調大不再藏住違規**：以前靠大容差通過的溢出、被切、高度超出現在是 exit 1。
  容差只放寬「這支工具重算的寬度跟匯出端差多少還算對得上」。

## [0.17.0] - 2026-12-26

2026-12-24 全面稽核找到的問題。多數是「以前會亮綠燈、其實沒看到」，所以退出碼會變 —— 先讀最後的 Upgrading。

### Changed
- **套件、Action 與 README 的一句話說明不再只寫「WPF XAML」**：改成「WPF、WinUI 3、UWP、Avalonia」，NuGet 的標籤也補上這幾個框架。
  判定沒變；`resources` 那一節說的「`check` 量不到的畫面」也改成點名 .NET MAUI、Xamarin.Forms。

### Fixed
- **讀不進來的 `.resx`／`.resw` 不再被默默丟掉。** 以前 `Strings.de.resx` 多一行 `<!DOCTYPE …>` 或一段合併衝突標記，
  整個德文就從 `check` 裡消失，退出碼從 1 變成 0／PASS，stderr 一個字都沒有。現在 `check` 與 `budget` 點名那些檔
  （主控台、Markdown 的「Parse failed」、JSON 的 `summary.unreadableStringTables`），而且會改變這一次答案的那些擋成 exit 3：
  來源語言的一定算；譯文只在這一次真的要檢查那個語言時算（`--source-only`、`--pseudo`、`budget` 不看譯文，
  `--culture` 只看點名的）。`--culture de` 而德文那份讀不進來，以前是 exit 2「沒有那個語言」，現在是 exit 3。
- **XAML 大多讀不進來時不再 exit 0。** 讀不進來的檔一個文字位置都沒有，所以可解析率對它是瞎的：
  1 個正常的檔加 20 個讀不進來的，以前是 `resolution 100%`、exit 0。現在剖析成功的檔佔全部 XAML 不到
  `--min-coverage`（`check` 預設 60）就是 exit 3，門檻與說法跟 XamlKeys 同一道門。`budget` 的下限預設 0，所以只在設了下限時開火。
- **`screen` 會檢查 `requiredControls`。** 以前讀了這一格卻沒有用：清單要 `save` 與 `cancel`、紀錄只交 `save`，
  照判、可能 exit 0 —— 少交控制項只會讓「判定了」的比例上升。現在少一個就是 exit 3，點名少了哪些。
- **`singleLine` 真的會判。** 以前這一格一定要寫、讀進來之後沒有任何地方用，單行的控制項排成兩行照樣通過。
  現在 `singleLine: true` 而匯出端排成不只一行（觀測到的 `lineCount`，或字串本身帶換行）是新的違規
  `text-wrapped`；紀錄一行都沒排出來（`lineCount` 0）說不出是不是單行，計成 `unknown-line-count`、不算判過。
- **情境清單照上游 `scenario.schema.json` 讀。** `scenarioFormatVersion` 必填、只收 1（以前不看）；
  `requiredRules.XamlFit` 讀進來，點名這個版本沒有的規則是 exit 2（以前不看）；`controls` 底下省略的欄位取
  最嚴的預設，只寫了別支工具欄位（例如 `textContrast`）的控制項不再讓整份 exit 2 —— 一份清單四支共用。
- **`screen` 的情境對不上改成 exit 2**（以前 3）：給錯檔是用法錯誤，不是量測不可信，四支同一個答案。
  畫面資料、指紋、情境清單讀不了時，訊息現在說得出是哪一份。
- **`check --write-baseline` 不再把沒看到的結果記成 baseline。** 以前在任何「不可信」的閘門之前就寫檔、exit 0；
  現在結果不可信時不寫檔、exit 3，說「baseline not written」。配 `--baseline`（以前舊的被默默忽略）或
  `--json`／`--md`／`--sarif`／`--msbuild`（以前報告一份都沒寫）是用法錯誤 exit 2，在讀任何東西之前就擋。
- **`--pseudo` 真的永遠不擋 build。** 以前 `--fail-on warn` 讓它 exit 1、`--msbuild` 印 `error XF0001`；
  現在永遠不是 1、MSBuild 只有 warning，並說一句 `--fail-on` 對它沒有作用。
- **`check --source-only --culture X` 是 exit 2。** 以前 `--culture` 被默默忽略，看起來像檢查了那個語言。
  設定檔的 `cultures` 不受影響（命令列的 `--source-only` 本來就蓋過它）。
- **`fonts export --out` 寫不進去是 exit 2 加一句話。** 以前資料夾不在就默默建一整棵目錄樹；路徑上卡著一個檔案
  是未處理例外、印堆疊追蹤。現在資料夾要先存在（在掃字型之前就檢查），寫入失敗也是 exit 2。
- **`fonts export --family` 沒對到的會點名。** 以前部分對到時 exit 0、一個字都沒說少了哪一套；
  現在列出沒對到的名字，一個都沒對到時也點名、exit 2。
- **`resources` 用設定檔的 `exclude`，也收 `--exclude`。** 以前設定檔的 `exclude` 讀進來卻沒有傳下去，
  命令列的 `--exclude` 是 exit 2 —— 不出貨的舊資料夾裡一個壞掉的 `.resx` 就擋死整個指令。
- **SARIF 的頂層鍵改成 `"$schema"`**（以前是 `"schema"`，驗證器與編輯器認不出這是 SARIF）。
- **`--lang zh-Hant` 還剩的三句英文翻了**：「找不到度量檔」、`--only` 的說明行、「只有 X% 是 WPF」。
  三句都改成寫在 `Note(…)` 裡，ChineseTests 查得到（以前查不到，所以沒人發現）。
- **量不到的字，建議匯出的字型照 WPF 的補字規則講**：以前一律說「Segoe UI Emoji 或 Segoe UI Symbol」，
  對中日韓的字是錯的（WPF 拿 Yu Gothic UI、Microsoft JhengHei UI 這一類補）。只改建議那一句，判定不變。
- `--help`：`resources` 與 `screen` 的 `--lang` 不再說它管 Markdown／JSON／SARIF／MSBuild／CSV（這兩個指令不寫報告檔）；
  `xamlfit --rules` 那一行補上 `[--lang en|zh-Hant]`。README 寫明 `--rules` 只收 `--lang`。
- `THIRD-PARTY-NOTICES.md` 補上六份內嵌量測表（Avalonia SimpleTheme／SemiTheme、WinUI 3、UWP 三份）的來源與授權；
  測試會檢查 XamlFit.Core 內嵌的每一份資料檔都有一段。微軟那四份量的是元件的授權條款還沒審過，照實寫。
- Action 的 `fail-on` 說明改成實話：設定檔沒有這一項，省略就是 `fail`（以前說「省略就用設定檔的值」）。
- README 改成實話：「應用程式從 45% 到 100%」跟表對不上（最後加的五個是 0%～38%）；「同一種 baseline 形狀」
  改成「同一套退出碼、同一種棘輪做法，但每支的 baseline 檔是自己的」。
- CI：「壞的 input 被拒」「Linux 上 export-fonts 被拒」兩條以前只看步驟有沒有失敗（任何原因都綠），
  現在斷言是被那個 input 擋下、而且什麼都還沒裝；另外加一份指向不存在來源的 workspace `nuget.config`，
  Action 照樣裝得起來。
- README 與 `--help` 的 `check` exit 3 清單補齊：以前漏了「幾乎不是 WPF」「一個可在地化的位置都沒有」
  「有譯文卻一筆都沒量到」三種（加上這一版新加的兩種）。

### Security
- **`resources` 印出來的 `.resx` 內容會先逃掉。** 檔名、鍵、語言碼與訊息以前原樣印到主控台：一個叫
  `##vso[task.setvariable …]` 的鍵就能改 Azure Pipelines 後面步驟的變數。現在跟 `check` 一樣拆開 `##vso[`／`##[`、
  逃掉換行；開頭（空白之後）的 `::` 也拆開，GitHub Actions 的 `::指令::` 不再成立。
- **檔案的符號連結不跟。** 目錄的連結本來就不進去，檔案的卻照讀：一個叫 `Strings.resx`、指向 repo 外面任何
  XML 的連結，內容會被讀進來、印到 CI 的 log 上。現在 `.xaml`／`.axaml`／`.resx`／`.resw` 的檔案連結一律跳過
  （OneDrive 的雲端檔不是連結，照讀）。
- **設定檔的 `metrics`／`resx` 不收網路（UNC）路徑**（`\\server\share`、`//server/share`，exit 2）。設定檔在 CI 上
  是 PR 的一部分，Windows runner 打開 UNC 路徑會先拿自己的身分去跟那台機器驗證。NT 裝置前綴（`\\?\UNC\…`、
  `\\.\…`、`\??\UNC\…`）也算：開頭是斜線或反斜線、第二個字是斜線、反斜線或 `?` 就擋，每個 OS 都擋；
  相對路徑組合上設定檔的資料夾之後再檢查一次（設定檔本身放在網路磁碟上的情況）。本機絕對路徑與 `../` 照收。
- **壓縮的度量檔解開超過 256 MB 就拒讀**（exit 2）。以前沒有上限：幾 KB 的 gzip 可以解成好幾 GB、吃光 runner 的記憶體。
  量過最大的真實度量檔約 38 MB。
- **設定檔問題清單與度量檔的 `generatedOn` 逃掉再印**（`check`／`budget` 的 `metrics:` 那一行、`fonts list`）。
  以前一個叫 `##vso[…]` 的屬性名或日期欄位原樣印到 CI 的 log。
- **GitHub Action 不在 workspace 裡裝工具。** `dotnet tool install` 會讀目前資料夾往上每一層的 `nuget.config`，
  而 workspace 裡那份是 pull request 的一部分 —— 一行設定就能讓 runner 從別人的 feed 裝一個同名套件來跑。
  現在在 `$RUNNER_TEMP` 底下的空資料夾裡裝；私有 feed 請放在 runner 的使用者層級 NuGet 設定。
- **Action 的 `version` 以 `-` 開頭會被拒收**（以前會被 `dotnet tool install` 當成旗標）。
- **發版流程的版本號經 env 進 shell**，不再在 `run:` 裡展開 `${{ … }}`；tag 不是 `v<SemVer>` 就在第一步停。
  （tag 的 glob 只管開頭，`v1.2.3$(…)` 這種名字照樣觸發，而那個 job 拿得到發版金鑰。）
- **2026-12-25 安全掃描的修正：PR 控制得到的輸入不再讓工具執行 CI 指令、跟著符號連結走到 repo 外、或卡住／吃光記憶體。**
  量測的數字一個都沒變（55 個語料專案的 `budget` 與 `check --pseudo` 輸出逐位元組相同，Avalonia 那一趟也比過）。
  - **印到 log 之前全部逃掉**：設定檔的 `resx`／`cultures`／`metrics`／字型名、資料夾與檔名（外部佈景的範圍、`budget`
    「最擠的位置」、`--only`、`wrote …`）、finding 說明裡的 XAML 屬性值、讀不進來的度量檔／baseline 的剖析錯誤、
    `fonts export --merge` 的錯誤、不認得的指令與參數。正常的輸出一個字都不變。
  - **符號連結不跟（exit 2）**：掃描根、`--resx` 的資料夾（或目前的資料夾以下、它們上面的某一層）是連結；根目錄旁邊的
    `xamlfit.config.json`、自動找到的度量檔是連結；設定檔的 `metrics`／`resx` 經過連結；報告（`--json`／`--md`／`--sarif`／
    `--csv`／`--sites`／`--write-baseline`）與 `fonts export --out` 要寫的路徑是連結（以前會照連結寫過去，懸空的還會把目標建出來）。
    上層的 `Directory.Build.props`／`Directory.Packages.props` 是連結就不讀。真的要用連結的專案，請給實際的路徑。
    路徑在目前的資料夾外面時（Action 的 `working-directory: sub` 配 `--sarif ../reports/r.json`），從它所在的 checkout
    （往上最外層有 `.git` 的資料夾）起每一層都查；找不到 `.git` 就照舊只看最後一段。
    Action 的 `working-directory` 本身或它上面某一層是連結時，在安裝之前就 exit 2（進去之後工具已經在連結的另一邊，查不到）。
    寫法不同（`..`、`//`、`./`、大小寫、UNC）照樣擋：照實際進資料夾的順序逐段查，workspace 從哪一層開始用實體比
    （`-ef`），不比字串；不存在的 `working-directory` 也拒收（逐段查完才問存在，不先跟著連結走）。
    找 checkout 時指向 UNC 的連結不穿過；checkout 在一個不在目前資料夾上面的連結底下時，報那個連結。
    「會不會連到網路上」逐跳查：連結的目標路徑上任何一層是連到 UNC 的連結也算，報的是那一個（以前只看第一跳的字面，
    `a → /x/b/c`、`/x/b → \\server\s` 會被放行）。
    相對的目標照實體的資料夾解、`..` 兩種解法（實體、字面）都問而且要一樣；每個連結只問一次、整條路最多 64 個；
    Windows 上只有本機磁碟的磁碟機代號算本機（網路磁碟機、`GLOBALROOT`、其他裝置路徑都當成網路）。
    Windows 上讀連結的原始 reparse 資料（.NET 的 `LinkTarget` 會把 `\??\unc\…` 整理成看起來像相對路徑的樣子）；
    相對的目標也照寫出來的資料夾解一次（經過 junction 時 Windows 可能那樣解），每一種解法都要一樣。
    穿過連結之後的 `..`、Windows 會改寫的路徑段（結尾是 `.` 或空白、CON／NUL／COM1 這類裝置名）一律當成會連出去。
  - **度量檔讀檔本身也有 256 MB 上限**，管線與裝置（設定檔寫 `/dev/stdout` 這種）直接拒讀，不再卡到 CI 逾時。
  - **重複定義灌出來的組合有上限，超過的位置是「量不到」（說明為什麼）**：樣式的 `BasedOn` 鏈最多走 1,000 步、
    範本巢狀求值 1,024 次、UserControl 的放置關係 64 層、`gridPanels` 最多 1,000 欄、度量檔展開 16,777,216 筆、
    字距子表 2,000 個（後兩個超過是 exit 2）。語料裡最多分別是 32 步、6 次。另外十幾處二次方的走法改成查表或快取，答案逐位元組相同。
  - **漏翻一個語言最多列 20,000 筆、全部最多 200,000 筆**，超過的併成那個語言的一筆（鍵 `… (more)`，同一種、同一級）；
    `check` 要量超過 500 個語言時不量、exit 3（每個語言要重掃整個專案一次），用 `--culture` 挑。
  - **`--lang zh-Hant` 的翻譯比對逾時不再讓工具當掉**，那一句照英文印。
  - **CSV 裡含分號的欄位包引號**（分號地區的 Excel 照 `;` 切儲存格，第二格可以是公式）；`--csv-raw` 不變。
  - **Action 的 `version` 以 `@` 開頭、或含 NuGet 版本以外的字元會被拒收**：`dotnet` 把 `@檔名` 當回應檔展開，
    會繞過「不准以 `-` 開頭」那一道。

### Upgrading
- **Action 沒寫 `version` 時，裝的是跟這一版 Action 一起發的那一版工具，不再是 NuGet 上最新的。**
  以前 `uses: …@vX.Y.Z` 而沒寫 `version:` 的 workflow，今天跑和下個月跑可能裝到不同版的工具 ——
  什麼都沒改，判定卻自己變了，新工具也可能不認得這一版 Action 傳的旗標。
  寫了 `version:` 的照舊裝你寫的那一版。要跟著最新的走，寫 `version: '0.*'` 這種範圍。
  `scripts/verify-readme-facts.sh` 多守一件事：`action.yml` 的預設版本 = CHANGELOG 最新的已發佈版本（`--update` 一起改）。

- **`screen` 的情境清單要加 `"scenarioFormatVersion": 1`**，沒有就是 exit 2。
  `requiredControls` 列的每一個控制項，紀錄裡都要有，不然 exit 3。`singleLine: true` 的控制項排成兩行
  現在是 exit 1（`text-wrapped`）—— 以前那一格沒有作用，如果它其實可以換行，改成 `false`。
  情境對不上從 exit 3 改成 exit 2。
- **`check --write-baseline`** 在不可信的專案上從 exit 0 變成 3、不寫檔；配 `--baseline` 或報告旗標從 0 變成 2。
  CI 裡如果有「先 `--write-baseline` 再看報告」寫在同一行的，拆成兩次執行。
- **`fonts export --out`** 指向不存在的資料夾從 0（自動建）變成 2：先 `mkdir`。
- **GitHub Action**：私有 feed 寫在 repo 的 `nuget.config` 裡、靠它裝 XamlFit 的，改寫到 runner 的使用者層級
  NuGet 設定（`~/.nuget/NuGet/NuGet.Config`、`%APPDATA%\NuGet\NuGet.Config`）。
- **`check --pseudo --fail-on warn`** 從 1 變成 0；**`check --source-only --culture X`** 從 0 變成 2。
- 設定檔的 `metrics`／`resx` 寫成網路路徑的，從「照讀」變成 exit 2：改成本機路徑。
- **`check`／`budget` 可能從 0 或 1 變成 3**：專案裡有讀不進來的 `.resx`／`.resw`（以前那些語言根本沒檢查），
  或讀不進來的 XAML 多到剖析成功的不到 `--min-coverage`。修好那些檔，或用 `--exclude` 把它們排出掃描範圍。

## [0.16.0] - 2026-12-23

### Added
- **XamlFit 會量 WinUI 3 了，不用設定。** 專案檔（往上最近的 .csproj／.vbproj／.vcxproj，或它吃到的
  Directory.Build.props）引用 `Microsoft.WindowsAppSDK` 或寫了 `<UseWinUI>true</UseWinUI>` 的 WinUI 檔，
  用 WinUI 3 預設主題自己的內距表、Segoe UI 14、在 100% 把字寬進位到整數像素去量，跟 WPF 的結果併在同一份報告裡。
  版面規則拿 `prototype/WinUiOracle --layout` 對照真的 WinUI 3 視窗（Windows App SDK 1.7）：55 案 52 一致、3 案偏保守、0 案高估；
  WinUI 的字寬跟 Segoe UI 的度量 108/108 相同。
  **WinUI 3 與 UWP 的 XAML 長得一樣，內距卻不一樣**，所以分不出來的照舊「找到、點名、不分析」：UWP、Uno、往上找不到專案檔的。
  **讀不懂的一律量不到**：還沒對照過的控制項（NavigationView、Expander、ContentPresenter、社群工具包的控制項⋯）、
  不是 0 的 `CharacterSpacing`、專案外的樣式（包括 WinUI 自己的 `AccentButtonStyle` 這類具名樣式）。
  `x:Uid` 的字是 .resw 的值、不是 XAML 上寫的字 —— 那個位置當成資源字串（`Key.Property`），字從專案的 .resw 來（見下面）。
  - `--rules` 的框架一節：WinUI 3 從「找到、點名、不分析」搬到「讀取」。
  - 語料（`scripts/corpus-fetch.sh`）多抓專案檔，不然語料裡的 WinUI 3 專案分不出來、對這個改動會回報「沒有漂移」。
    專案檔也讓 WPF 佈景套件的版本讀得到，所以凍結表裡 WPF 那邊也有幾種理由的位置數變了（main 跑同一份語料一樣）。
- **XamlFit 會量 Avalonia 了 —— 設定檔寫上 `"avalonia": { "defaultFontFamily": "Inter" }` 之後。**
  沒寫的話行為完全沒變（Avalonia 的檔照舊「找到、點名、不分析」，主控台多一行說要寫哪一格；
  55 個語料專案凍結的數字一個都沒動）。寫了之後 `check` 與 `budget` 用 Avalonia 自己的
  FluentTheme 內距表、14 號字、在 100% 把字寬進位到整數像素去量，跟 WPF 的結果併在同一份報告裡。
  版面規則拿 `prototype/AvaloniaOracle --layout` 對照真的 Avalonia：59 案一致、2 案偏保守、0 案高估。
  **讀不懂的一律量不到，不照預設值算**：App 的主題不是單純的 FluentTheme、樣式或資源從掃描範圍外引進、
  重新定義 Fluent 範本讀的資源鍵、會改寬度的 `<Style Selector>`、隱含的 `ControlTheme`、還沒建模的控制項。
  主題**以 App.axaml 所在的資料夾為單位**判 —— 一個 repo 裡別的範例換了主題不會把這個 App 一起擋掉
  （語料實跑：第一版這樣擋掉了 avalonia repo 裡 1,030 個 TextBlock）。
  13 個公開 Avalonia 專案實跑：大部分文字照實報成量不到（Semi、SukiUI、Simple 主題、自訂樣式），
  量到的那些逐一對過原始碼。
  - `--rules` 的框架一節多一列「reads when declared」。
- **Avalonia 的兩份量測資料（ROADMAP 0.x 第 6 項的第一步，上面那一條用的就是它們）。**
  - `data/avalonia-fluent-chrome.json`：Avalonia 12.2.2 `FluentTheme` 下 19 種內建控制項的外框（Button 18、CheckBox 28、
    TextBox 18 且最小 64、ComboBox 44⋯），格式跟 `control-chrome.json` 一樣。`prototype/AvaloniaOracle --chrome-json` 在
    headless 平台＋Skia 上量出來，不是抄主題 XAML；沒有範本的元素清單用反射問 Avalonia 自己的型別。
    跟 WPF 的表**互不收對方的元素**（同樣叫 Button，WPF 是 4、Avalonia 是 18）。視窗外框與捲軸都是 0：
    `Window.Width` 是客戶區寬，Fluent 的捲軸自動隱藏、疊在內容上。
  - 內嵌的 Inter 3.019 度量（`Avalonia.Fonts.Inter` 帶的六個字重，`WithInterFont()` 實際用的檔）。
    Inter 是 SIL Open Font License 1.1，可以隨套件走 —— 這是套件唯一帶的度量檔，商用字型照舊不帶。
    用它算的寬度**無條件進位到整數**之後，跟 Avalonia 實際排出來的 28/28 相同（12～20pt × 7 個字串；
    Avalonia 在 Windows、Ubuntu arm64／x64、macOS 上排出來逐字一樣）。套件大約多 270 KB。
- **Avalonia 的 SimpleTheme 與 SemiTheme 也量了。** 每個 App 照它的 `App.axaml` 套的那一套量，一個檔只被一趟量：
  SimpleTheme 用自己的內距表（捲軸佔位 18 px）與 12 號字；SemiTheme（Semi.Avalonia 12.0.1、12.1.0.1、12.2.0 三版量出來的內距與字重逐格相同）
  用自己的表與 14 號字，**只在 `avalonia.defaultFontFamily` 是 Inter 時量** —— Semi 自己指定一串字型，App 沒註冊 Inter 就落到後面的系統字型。
  Semi 的按鈕家族（Button、ToggleButton、RepeatButton）用 SemiBold 畫字：按鈕自己沒寫字重就照 600 量（不補會量窄 1～2 px，`--layout` 有 5 案高估）。
  Semi 的附屬主題（`SemiPopupAnimations`、`ColorPickerSemiTheme`、`DataGridSemiTheme`、`UrsaSemiTheme`、`AvaloniaEditSemiTheme`）可以擺在旁邊；
  `UrsaSemiTheme` 會改 Ursa 的 ToolBar／ButtonGroup 裡的 Button、CheckBox、ComboBox、ToggleButton，那幾個量不到。
  `prototype/AvaloniaOracle --layout` 三套各對一次（`AVALONIA_ORACLE_THEME=fluent|simple|semi`）：0 案高估。
  - 內距表 `avalonia-simple-chrome.json`、`avalonia-semi-chrome.json`；表多一個 `fontWeight` 欄（`--fonts` 量的：只記跟 TextBlock 不同、而且本地值蓋得過的）。
    Semi 表的資源鍵是三個版本的聯集（產生器的 `AVALONIA_ORACLE_UNION_KEYS`）：12.0.1 有 5 個鍵後來拿掉了，專案定義了照樣改得到內距。
  - `--rules` 的框架一節、`check` 的「avalonia font」那一行講出三套主題。
- **UWP 也量了，不用設定。** 專案檔寫 `<TargetPlatformIdentifier>UAP</TargetPlatformIdentifier>`（傳統 UWP）或
  `<UseUwp>true</UseUwp>`（.NET 的 UWP）的檔，走跟 WinUI 3 一樣的改寫與版面規則，但用**自己的內距表**：
  App.xaml 沒有 `XamlControlsResources` → Windows 的 UWP 系統樣式（Button 內距 20）；合併了 WinUI 2 的
  `XamlControlsResources` → 照專案引用的 `Microsoft.UI.Xaml` 版本用 2.7 或 2.8 的表（Button 24；ListViewItem 2.7 是 24、2.8 是 28；
  DropDownButton、SplitButton 跟 WinUI 3 也不一樣，所以不能拿 WinUI 3 的表代替）。三套都是 Segoe UI 14、在 100% 把字寬進位到整數像素。
  三張表是新的 `prototype/UwpOracle` 在 Windows 11 上用 XAML Island 裝真的 `Windows.UI.Xaml` 量的（WinUI 2 用機器上裝的框架套件），
  `--layout` 跟 WinUI 3 同一組 55 案，三張表各 52 一致、3 案偏保守、0 案高估。
  **量不了的照樣點名、方言名講原因**：別的 WinUI 2 版本、`ControlsResourcesVersion="Version1"`、版本寫成 MSBuild 屬性、
  沒有 App.xaml 的（類別庫）、以及引用了 `Microsoft.UI.Xaml` 卻沒在 App.xaml 合併 `XamlControlsResources` 的
  （可能在程式碼裡合併；照系統樣式量 Button 會少扣 4 px，錯在「放得下」那一邊）。
  - 內距表 `uwp-chrome.json`、`uwp-winui27-chrome.json`、`uwp-winui28-chrome.json`；`--rules` 的框架一節多一列 UWP；
    `check` 多一行「uwp font」。
  - `prototype/WinUiOracle` 的 Chrome.cs、Layout.cs 改成兩支對照程式共用（`#if UWP_ORACLE`），重產 `winui-chrome.json` 時說明文字會略有不同。
  - 中文 README 補上原本漏掉的 WinUI 3 一節。
- **WinUI 3 與 UWP 的 ComboBox、`Grid.ColumnSpacing` 量得到了。** ComboBox 的內距從顯示選中項目的 ContentPresenter 量
  （含下拉箭頭那一欄：WinUI 3 與 WinUI 2 是 50、UWP 系統樣式 44），四張表各加一列。`ColumnSpacing` 換成欄與欄之間的空白欄
  （第 c 欄變 2c、跨 k 欄變 2k−1），子元素的欄號讀不出來、或同一個檔有 Setter 設 `Grid.Column` 的，那個 Grid 量不到。
  `Auto` 欄裡的 ComboBox 寬度照選中的那一項決定，那種位置維持量不到。
  **樣式設的 `Spacing`／`ColumnSpacing` 以前被當成 0**（WinUiOracle：WinUI 實際 343、工具 363，高估），現在那個面板量不到；
  為垂直面板寫的 `Spacing` 被樣式改成水平的也一樣。`--layout` 73 案（WinUI 3 與三張 UWP 表）0 案高估。
- **WinUI 3／UWP 的 `x:Uid` 讀 .resw 了。** 每個專案讀它自己的 `Resources.resw`（`Strings/<語言>/Resources.resw`、
  `Resources.lang-<語言>.resw`，資料夾名稱大小寫不拘），鍵前面帶專案檔的相對路徑 —— PowerToys 這種一個 repo 幾十個專案的，
  同一個鍵在不同專案是不同的字，不會互相蓋掉。專案的 `<DefaultLanguage>`（沒寫是 en-US）那一份是來源語言，其他的拿去 `check`。
  巢狀的專案各讀各的；別的資源對應（`x:Uid="/Errors/Key"`）、帶其他限定詞的檔（`Resources.contrast-high.resw`）照舊不讀。
  `--exclude` 排除的資料夾裡的 .resw 也不讀。
  - 語料（`scripts/corpus-fetch.sh`）多抓 .resw（7 個專案 57 個檔）。powertoys 1,303 個 x:Uid 位置的字照專案從 .resw 讀到
    （「Cancel」「Bands」⋯）；凍結表只變了一個位置（.resw 的字是「1」，改列成符號）—— `budget` 算的是可用寬度，跟字本身無關，
    所以這段在語料上主要守的是「讀得到、歸對專案」，譯文的判定靠單元測試。
- **UWP 系統樣式的表在 Windows 10 那一代也對過了。** 在 Windows Server 2022（20348）與 Server 2025（26100）上用
  `prototype/UwpOracle --chrome-json` 重量：19 種控制項跟 Windows 11 量的逐格相同。
- **Avalonia 的 FluentAvalonia 與 SukiUI 量過了，結論是靜態量不了，報告講出原因**（以前只說「認不得這套主題」）。
  FluentAvaloniaTheme 在 App 啟動時才問 Windows 的系統字型（Windows 11 是 Segoe UI Variable、Windows 10 是 Segoe UI），
  而且 21 種控制項有 11 種內距跟 FluentTheme 不同（Button 18 → 24）；SukiTheme 用內嵌的 Quicksand 畫字、按鈕 15 號 SemiBold，
  CheckBox 與 Label 卻留在 App 的字型 —— 內距表一種控制項只放得下一組字型。兩套照舊量不到，只是理由對了。
  理由排在最前面：SukiUI 的示範 App 在 SukiTheme 前面先引用 AvaloniaEdit 的樣式，第一版報的是那一句，看起來像修掉引用就量得到。

### Fixed
- **文字元素自己寫了 `Width`、上面又有讀不懂的東西時，以前一律照那個 Width 算 —— 錯在「看起來裝得下」那一邊。**
  太寬的元素保持原寬、被外層裁掉：WinUI 實量水平 StackPanel 裡 `Width="360"` 的 TextBlock（前面有兄弟、Spacing 由樣式設）
  只看得見 343，工具說 360。現在那種位置只知道「最多這麼寬」：`check` 連那個寬度都放不下照樣報，放得下不判、不再算成量到。
  讀不懂的東西上面一路到根都沒有寬度上界時（沒有東西裁它）照舊照 Width 算。
  `prototype/WinUiOracle` 加了兩案（拿掉修正時兩案都是 360 對 343），WinUI 3 與三張 UWP 表都是 78 案 75 一致、3 偏保守、0 高估；
  WPF 的 `prototype/LayoutOracle` 285 案 0 高估。
- **只知道寬度上界的位置，字型讀不出來時也會被拿去判。** 同一排有寬度讀不出來的兄弟時，`check` 拿上界判「連這麼多都放不下」，
  但那條路沒檢查字型：綁定的 `FontFamily`／`FontSize` 照預設值量。現在字型讀不出來、度量檔沒有的，就照字型的原因列成量不到。

### Upgrading
- **專案裡有 UWP 的檔，結果會變**：以前那些檔是「不是 WPF、沒分析」，現在用系統樣式或 WinUI 2.7／2.8 的表量、會報 finding，
  `check` 的退出碼可能從 0 變成 1；整個專案都是 UWP 的話以前是 exit 3，現在照分析結果走。量不了的那幾種照舊點名，
  但方言名從「WinUI/UWP」換成帶原因的名字（例如「UWP + WinUI 2.6 (not measured)」）。
  語料 55 個專案裡只有 stylophone（WinUI 2.7）變了：文字位置 0 → 93、exit 3 → 0。
- **Avalonia 專案套 SimpleTheme 或 SemiTheme 的，結果會變**：以前那些檔一律「主題不是 FluentTheme、量不到」，現在照那套主題量、會報 finding。
  語料（借 XamlA11y 的 13 個 Avalonia 專案）：netsparkle 量到的位置 16 → 25、沒有新的 Avalonia finding；semi-avalonia、ursa、v2rayN 照舊量不到，
  理由從「只認 FluentTheme」換成實際卡住的那一件（專案改了主題的資源鍵、引了掃描範圍外的樣式）。
- **專案裡有 WinUI 3 的檔，結果會變**：以前那些檔是「不是 WPF、沒分析」，現在會量、會報 finding，
  `check` 的退出碼可能從 0 變成 1。整個專案幾乎都是 WinUI 3 的話，以前是 exit 3（結果不可信），現在照分析結果走。
  度量檔裡要有 Segoe UI（跟 WPF 一樣）；沒有的話那些位置報成量不到。
- 語料 55 個專案裡：powertoys 量到的位置 6 → 29、卡住的 28 → 609（多數是還沒對照的 WinUI 控制項與專案外的樣式，照實列出），
  autodarkmode 從 exit 3 變成 exit 0。
- **量到的位置可能變少**（上面 Fixed 的兩條）。語料 55 個專案裡 12 個變了，合計約 60 個位置從「量到」變成「卡住」
  （mahapps 26 → 15、nugetpe 6 → 0、bettergi 49 → 40、textgrab 74 → 65⋯）：都是元素自己寫了 Width、外面是讀不懂的視窗類別、
  第三方控制項或 Auto 欄。這些位置以前算成「放得下」並不是量出來的。`--min-coverage` 設得很緊的專案，可解析率可能掉到門檻下。
  另外約 160 個只知道上界的位置，理由從「同一排有讀不懂寬度的兄弟」換成真正卡住的字型原因（FontFamily／FontSize 讀不出來）。

## [0.15.0] - 2026-12-17

### Changed
- **幾乎整個專案都是別的框架時，`budget` 與 `check` 改回 exit 3（結果不可信），不再是 exit 0。**
  以前這道門只在「**一個** WPF 檔都沒有」時才開火。差一個檔就不開 —— 而 591 個檔的
  Avalonia repo 裡混進 3 個 WPF 測試用的檔，就足以讓它放行：工具照樣在那 3 個檔裡量到
  1 個字串、算出 `resolution` 100%，然後回 exit 0。588 個檔連掃都沒掃。
  ⚠ **`--min-coverage` 對這件事完全是瞎的**，所以調它救不了：不是 WPF 的檔不進
  `resolution` 的分子，也不進它的分母。那是「掃到的東西裡算得出來的有多少」，
  這裡問的是「掃到的東西佔專案的多少」—— 兩個不同的問題。
  現在看得懂的方言不到全部 XAML 檔的 **10%** 就 exit 3，訊息講出實際比例
  （`only 0.5% of the 591 XAML file(s) is WPF`）。那個 `!!` 警示行本來就會印，
  變的只是 CI 會不會綠。
  ⚠ **升級必做**：混用框架的 repo 如果本來靠 exit 0 過關，現在會紅。
  **不要調旗標**（調不動，這個門不吃 `--min-coverage`）—— 把路徑指到 WPF 那個子目錄，
  或用 `--exclude` 排掉別的框架那幾層；分母跟著縮小，這道門自然就不開火了。
  10% 是實查選的（2026-12-16，這裡 55 個語料專案 ＋ XamlA11y 的 55 個）：外來檔佔 100% 的
  有 8 個、本來就已經 exit 3；這條線只多擋到 1 個（`avalonia`）。線再往下拉會擋到
  `powertoys`、`scottplot` 這種真的混用、WPF 那半邊答得出來的專案 ——
  而永遠開火的閘門會被關掉。
  XamlA11y 同一天也改成同一條線、同一個常數值，所以同一個 repo 在兩支工具上
  得到同一種「這不是我能回答的專案」。

### Added
- **`exitCode` in the JSON report** (`budget` and `check`). The number the tool returns to the
  shell is now recorded in the report it writes, so a consumer does not have to recompute it from
  `resolution` and `--min-coverage` — that would be a second copy of the gate's rule, and two
  copies drift. A new field; `schemaVersion` is unchanged, as consumers must ignore fields they
  do not know.
- **A corpus comparison of its own** (maintainers only; nothing in the package changes).
  `scripts/corpus-fetch.sh` clones the 55 public projects pinned in `docs/corpus.tsv`,
  `scripts/corpus-run.sh` audits each one, and `scripts/corpus-freeze.mjs` either compares the
  result against the frozen numbers (exit 1 on drift, 2 when it cannot run) or repastes them with
  `--update`. Two tables are frozen: `docs/corpus.tsv` holds each project's file count and the
  six classes a text slot can fall into, plus its exit code; `docs/corpus-reasons.tsv` holds every
  distinct reason a slot could not be measured, with how many slots and projects it covers — the
  per-project totals alone would report "no drift" when two reasons swap an equal number of slots,
  which is exactly what a change to the *could not see it* half looks like.
  ⚠ The metrics the corpus run uses are **synthetic** (`samples/corpus/xamlfit.fonts.json`,
  generated by `prototype/DemoMetrics --corpus`): the demo font's widths, filed under the family
  names the corpus writes in its XAML so the measurement path is exercised. The pixels are
  fabricated, so no pixel and no finding is frozen; the tables guard *whether the analysis
  changed*, not whether the numbers are right.

### Fixed
- **A XAML file whose root element carries a prefix was analysed as the wrong framework.**
  `DialectOf` only read the root element's *own* namespace. In
  `<cont:BaseWindow xmlns="https://github.com/avaloniaui" xmlns:cont="clr-namespace:…">`
  the root element lives in the `clr-namespace:` namespace, so none of `ForeignDialects`
  matched; the scan then saw `clr-namespace:` and returned "WPF, marked" — and *marked* means
  `ResolveAmbiguousDialects` never reconsiders the file. It now also reads the **declared
  default namespace**, and both checks run **before** the `using:`/`clr-namespace:` heuristic.
  ⚠ The ordering is part of the fix, not a tidy-up: a file that declares `avaloniaui` and also
  carries a `using:` prefix was returned as **WinUI/UWP** by the heuristic — 41 of ImageGlass's
  63 files.

### Upgrading
- **Text slots you were being given pixel budgets for may disappear.** Those slots were being
  measured with WPF's padding tables, default fonts and layout rules; Avalonia's are different,
  so the budgets were fabricated. Measured over five Avalonia projects: SukiUI **92 localizable
  slots → 0**, Ursa **8 → 0**, NetSparkle 27 → 22. Dialect counts: ImageGlass
  `Avalonia 20 + WinUI/UWP 41` → `Avalonia 63`, SukiUI 216 → 219, Ursa 320 → 324.
  ⚠ **A slot that vanished was never a slot this tool could judge.** Do not read the drop as
  lost coverage — read it as a number it should never have printed.
- **A project can go from a verdict to exit 3.** That is the intended direction: if none of the
  files is WPF, this tool has no business measuring them. Mixed trees are unaffected — the
  non-WPF files are named in `foreignFiles` and skipped, as before.

## [0.14.0] - 2026-12-15

### Added
- **量測入口開始判換行的字放不放得下**（`TextFitAudit`、`MeasuredHeightViolation`）。在這之前
  **每一筆**換行的字都回 `unverified-height`，理由是「共用格式沒有可用高度那一格」—— 那句話
  2026-12-15 起不成立了（格式 1.5 加了 `text.availableHeight`）。
  - 新判定 `text-taller-than-visible`，**退出碼 1**。⚠ 接線真的驗過：把 `Decide` 的那一項拿掉，
    主控台照樣印 `!! FAIL`、**退出碼卻是 0** —— 謊報健康那個方向。`verify-cli.sh` 新增的那一條
    （`screen, wrapped text taller than what can be seen`）抓得到它，單元測試抓不到。
  - **刻意不共用 `MeasuredFitViolation`**：那個記錄的欄位叫 `NeedsPx`／`ActualWidth`，把一個高度
    塞進叫「寬」的欄位就是說謊。兩種違規印出來的數字也不一樣。
  - ⚠ **沒帶那一格的紀錄照舊回 `unverified-height`**，而且**不要拿 `actualHeight` 去湊**：
    `lineCount × 行高` 恆等於它，自己跟自己比永遠「放得下」。三條測試釘住這一點。
- **第二支產出端也寫 `availableHeight`**（`prototype/CorpusRender/ScreenOut.cs`）。
  - 寫法跟第一支（XamlA11y 的 `TextCapture`）**刻意不同**：那支用 `Rect` 交集、寬高走同一趟；
    這支是逐軸算邊界的鏡像函式，因為「沒排版的祖先跳過」那道門本來就是逐軸的。
  - ⚠ **兩支拿同一份 XAML 對過帳了**（XamlA11y 的 `fixtures/text`，七格）：七格的「文字自己的高」
    與「看得到多高」**逐格相同**，含唯一兩者不等的那一格（`tootall`：37.24 對 20）。
    兩套獨立寫出來的走法給同一個答案，比兩邊寫得一樣有意義。
- **靜態入口的垂直裁切改成走祖先拿可用高度**（`HeightResolver`）。在這之前它只看元素**自己**宣告的
  `Height`／`MaxHeight`，而真實專案幾乎不那樣寫高度 —— 高度住在外面那顆 `Border` 或 `Grid` 的列上。
  現在從文字所在的元素往上走，找出第一個真的約束它的上界。
  - **是最近的那一個上界，不是最緊的那一個**（實量：固定 40 的列裡放 `Border Height="200"`，
    裡面文字的 `ActualHeight` 是 **200**）。取最緊的話那一案會報出一筆螢幕上不存在的裁切。
  - **走到會垂直捲動的祖先就停，沒有上界**。⚠ `ScrollViewer` 的垂直捲軸**預設會捲**，
    `Hidden` 也照樣捲，只有明寫 `Disabled` 才不捲 —— **跟水平那一側剛好相反**（那邊預設 `Disabled`）。
    清單（`ListBox`／`ListView`／`TreeView`／`DataGrid`）的高度**從來不是**項目內文字的上界，
    連明寫 `Disabled` 也一樣（實量：`ActualHeight` 照舊是 121.92，不是 40）。
  - **可捲的祖先要在「文字與上界之間」才算數**：`ScrollViewer` 裡面放固定 40 的列，那一列還是 40，
    文字照樣溢出去蓋到下一列。
  - **刻意不當上界的**：視窗自己的 `Height`（可以被拉大，宣告的是初始大小 —— 照寬度那一側
    `assumeWindowMinWidth` 預設關的先例）、`Auto` 列（會長高）、`*` 列與 `SharedSizeGroup` 列（算不出來）。
  - 報告會說出上界是誰給的（`<Border>`'s Height、`Grid row 0`…），不然使用者去那個元素上找
    `Height` 會找不到；`Padding`／`BorderThickness` 沒扣、同一疊前面的兄弟沒扣，兩件都印出來。
  - **二十案拿真的 WPF 對過**（`prototype/LayoutOracle --vertical`，0 WRONG），跨平台那一半由
    `HeightResolverTests`（26 條）守 —— oracle 只在 Windows 上跑、而且不在方案裡。
  - **語料（49 個公開專案）實測**：4909 個換行位置裡，**258 個拿到祖先宣告的上界、42 個拿到固定列的**，
    另外 **983 個正確地在可捲的祖先停下**（那些報出去就是假警報）。
    原文語言下 finding **一筆都沒變**（英文原文放得下那些框）；`--pseudo` 模擬膨脹時
    wpfsamples 的 `Graphics/Vector/MainWindow.xaml:106` 從 `reflow` 升成 `vertical-clip`，
    逐行對過原始碼：那個 `TextBlock` 在 `Height="20"` 的 Grid 列裡、自己沒宣告高度、中間沒有可捲的祖先。
- **`LayoutOracle --vertical`：垂直那一側的真值。** `FitKind.VerticalClip` 是 Fail 級，卻一直
  沒有任何 WPF 對照案例（憲法第 3 條），而行高用的是度量表的 hhea 公式、這支對照程式自己量
  換行用的是 `FontSize × FontFamily.LineSpacing` —— 兩條對不上的話誤報會直接擋版。現在三關：
  行高公式（三支字型逐位元組相同，**含一支 `lineGap` 不是 0 的**，不然那一項等於沒驗）、
  WPF 對六種高度上界各做了什麼、以及 `VerticalClip` 說的話跟事實一不一致。
  把現在**看不到**的形狀（固定 Grid 列、外層 Border、會裁的祖先、可以滾的 ScrollViewer）
  也釘成案例 —— 漏看要是已知的。

  ⚠ 少一支字型報 SKIP 不報紅（正黑體 UI 只有繁中 Windows 一定有），但「沒有 WRONG」不等於
  通過：驗到 0 支、或驗到的全部 `lineGap` 都是 0，都算這一關失敗。
  ⚠ `LayoutOracle` 整支在 CI 裡一次都沒跑過（既有的 285 案也一樣），所以這一關是手動驗收的一環。
- **第二個入口多一種寫法：`xamlfit --screen <f> --expect-fingerprint <f> --expectations <f>`**，
  旗標直接放在根指令上，不用先打 `screen`。`xamlfit screen --screen …` 完全沒變，兩種寫法
  同一條路、同一份輸出。

  **為什麼要多這一種**：四件套的第二個入口以前有四種形狀 —— XamlContrast 與 XamlKeys 是裸
  旗標、這支是 `screen` + 旗標、XamlA11y 是 `recording` + 三個位置參數。旗標是唯一四支都容
  得下的形狀：XamlContrast 與 XamlKeys 的第一個位置參數是掃描根，裸的 `screen` 關鍵字會跟
  專案裡同名的資料夾撞，而命令列語法是 XamlContrast 1.x 的凍結面 —— 它永遠加不了子指令。
  以 `-` 開頭的字則永遠不可能是子指令名，所以這個方向只能是**加別名**，不是改名。

  ⚠ `screen` 子指令**不會**被移除。
- **`.axaml` is scanned.** It is Avalonia's own file extension, and this tool reads WPF only — so
  scanning it is not about analysing it, it is about **being able to see it**. Before, a real
  Avalonia project was `0 XAML file(s)` to this tool, and that sentence reads exactly like
  *you pointed me at the wrong folder*. Now those files go down the path that already existed:
  found, named, not analysed, exit 3 if that is all there is.

  A WPF project has no `.axaml`, so its file list is byte-identical and its results cannot change.
- **`--rules` now says which frameworks it reads**, in the same place it says what it reports:
  `WPF` under *reads*, and `WinUI/UWP, Avalonia, .NET MAUI, Xamarin.Forms` under
  *found, named, not analysed*. The chrome table, the default font and every layout rule here were
  measured against real WPF windows; **claiming a framework without measuring it is worse than not
  supporting it**, so those files are named rather than guessed at.

  The section also records that **.NET MAUI will not be added** — a decision, not a backlog item.
  The same XAML measures differently per platform (`LineHeight` applies only to wrapped text on
  Android and to single lines on Windows; `FontSize` can be `OnPlatform`; `FontAutoScalingEnabled`
  lets the user's system text size change it at run time). *Does this text fit* has no single answer
  there, so there is no honest one to give.
- **The rule catalogue speaks Chinese**: `xamlfit --rules --lang zh-Hant`. `--rules` took no other
  argument before, so this is the one flag it accepts; an unknown language id is exit 2, not a quiet
  fall back to English.

  The slugs, severities, `[json only]`, option names and framework names stay English: they are
  identifiers — `--json`, SARIF and CI scripts match on them — and the columns are aligned around
  them, which double-width Chinese would break.

  English and Chinese sit side by side in the same `Lang.T` call rather than going through `Zh`,
  the table the report translation uses. That table exists because most of a report's sentences print
  only when some counter is non-zero, so finding them means scanning the source; the catalogue prints
  all of itself on every run. Side by side also lets each language wrap its own way — Chinese is
  double-width, so wrapping it at the English line breaks leaves every line half a sentence.

  ⚠ `RuleDoc.Full` stays English in both. Its only outlet is SARIF's `fullDescription`, which goes
  to the GitHub Security tab and is read by machines; translating it would mean forking a
  machine-readable output per language.

  The gate is the other way round from the report's: a line that comes out **identical in both
  languages** must be one of the aligned columns, so adding English prose without Chinese fails the
  build. This brings the catalogue level with XamlA11y's and XamlKeys'.
- **`--rules`: print what this tool reports, without measuring anything.** The last of the four
  tools' CLI differences. No project path needed — someone typing it does not yet know what to scan.

  Two sections, because mixing them would suggest the second one has pixel values: **width, measured**
  (the five width verdicts) and **translation completeness** (the four that have no pixels at all).

  Three kinds are marked `[json only]`: `reflow` and `hard-coded-text` are info (not defects, and
  noise in a Security tab), and `missing-resource-file` is a project setting rather than a defect on
  one line. The catalogue says so, and says why it matters — **an empty Security tab is not a clean
  project**. Not telling you is how "not analysed" gets read as "no problem".
- **`--exclude <fragment>` and `--only <file|folder>`: path filtering on the command line.**
  `"exclude"` was already a config key; the flag adds to it (repeatable, case-insensitive), so CI can
  narrow a run without editing the file next to the code. `--only` is new, and deliberately **not** a
  config key: "only look here this time" is a momentary intent, and in a config file it becomes a
  permanent shrinking of the report that nothing shows.

  The two are different mechanisms on purpose. `--exclude` filters the **scan** (excluded folders are
  never entered, so a style defined there goes missing and shows up as an unresolved width).
  `--only` filters the **report**: the whole project is still scanned, because styles, fonts, string
  tables and neighbouring elements' widths live in other files — scanning only the named file would
  measure it wrong, silently.

  Consequences, all pinned by tests (`ScanResult.Only`, `PathFilterTests`): `summary.files` keeps
  counting every file scanned, so it is larger than what the report covers, and the tool prints the
  active `--only` to stderr so the two numbers do not look like a contradiction; text sites, parse
  errors, non-WPF files and the `UseLayoutRounding` list narrow with it; the **blind-spot lists do
  not** (missing fonts, external themes, string tables) — looking at one folder fewer does not make a
  missing font appear, and shrinking "what the tool could not see" is how "not analysed" gets read as
  "no problem". An `--only` that matches no XAML file is **exit 2**, because zero text sites is exit 3
  and that reads as "this project has no text" instead of "you typed the path wrong".

  `--exclude` and `--only` belong to `check` and `budget`; `screen` and `resources` reject them
  (there are no XAML paths to filter there), rather than ignoring them silently. Eight new cases in
  `scripts/verify-cli.sh`.
- `--lang en|zh-Hant` prints the console output and the Markdown report in Traditional Chinese, on
  `check`, `budget`, `resources` and `screen`. English stays the default, and the English output is
  byte-for-byte what it was.

  **The JSON, SARIF, MSBuild and CSV outputs stay English, and so do `--help` and usage errors.** Those are
  read by programs: a consumer should not have to know which language the person who ran the tool picked.
  Verdict slugs (`overflow`, `placeholder-mismatch`) are identifiers, so they are not translated in any
  output. A language this version does not have is a usage error (exit 2), never a silent fall back to
  English — otherwise a typo in the tag looks like a tool that was never translated. `fonts export` is not
  translated: it prints the font-licensing notice for the metrics file, and a mistranslated licence notice
  is worse than an English one.

  Roughly 150 sentences, and most of them print only when some counter is non-zero, so a missing
  translation cannot be caught by looking. A test reads the source of every file that routes text through
  the translator, pulls out each sentence and asks the table for it: adding a note without translating it
  turns the test red. It found four real misses while being written, and the same sweep over the analysers
  covers the warnings they compose.
- `xamlfit screen` judges text in screen data that some other run recorded — a UI test, an export
  hook — written in the shared screen format. It does not run your app, and that is not a change to
  the one rule: the line has always been **who runs the app**, not where the numbers come from. This
  tool still starts nothing, drives nothing and injects nothing.

  It recomputes every width itself instead of believing the export. The recording carries
  `requiredWidth`, a number the exporter calculated; this command ignores it as an answer, recomputes
  it from the string and the resolved font with the same metrics `check` uses, and requires the two
  to agree within `--tolerance` (0.5 DIP by default). Disagreement exits 3 — not a finding, because a
  finding would claim the layout is wrong when what actually happened is that the two measurements
  cannot both be right. Believing the export would make this a subtraction machine, and an exporter
  that measures wrong would never be caught by anything.

  Where it cannot recompute at all (a font absent from the metrics file, a script it does not
  measure) the direction is deliberately asymmetric: "cut off" and "wider than its box" are reported
  either way, but "it fits" without a cross-check is `unverified-fit` — counted, never a pass. One
  false alarm against a release that ships clipped German is not the same mistake.

  | counted, never gated | what it means |
  |---|---|
  | `no-text-section` | this exporter does not measure text here (shared format §1.9: an absent section means "not measured", never "measured and fine") |
  | `no-policy` | the scenario list does not declare this control |
  | `unverified-fit` | the exporter says it fits and the width could not be cross-checked |
  | `clipped-elsewhere` | really cut off, but the control itself is wide enough — something outside it did the cutting, and the recording does not say what |

  Policy comes only from `--expectations`, a version-controlled scenario list. The screen data has no
  say, and not because this command politely ignores it: the shared format declares `ellipsisAllowed`
  and `singleLine` as properties that may not appear in a recording, so an export carrying policy
  fails to load (exit 2). The gate cannot be opened by the thing being measured. Ellipses the list
  does allow are still counted and printed — "this may be ellipsised" is a policy, not an absence of
  a problem.

  `--expect-fingerprint` is required: a fingerprint mismatch, a scenario list for another scenario,
  disagreeing measurements, or nothing decided at all all exit 3. `--fail-on` has no effect here, on
  purpose — every finding is an observed fact, so there is no warn level to move the gate to.

  **Nothing produces this data yet.** This entrance is written against the shared format and its
  sample recordings, so two things are not yet earned: the 0.5 DIP tolerance has not been calibrated
  against a real producer (0.5 is conservative — WPF's own layout rounding already moves text by
  0.5–1.2 DIP), and height is not judged (a wrapped string passes when nothing was cut; "it wrapped
  to four lines and the last one is below the panel" needs the available height).

  Three of the shared samples disagree with the upstream expectations table, and not because this
  tool judges them wrong: `pass.json`, `operation-complete.json` and `operation-interrupted.json`
  are marked `text-fits: pass`, and this tool answers "not trustworthy". The samples are synthetic,
  so their `requiredWidth` is an invented number that no metrics file can reproduce — and this is the
  only one of the four consumers that recomputes. Either the samples need a companion synthetic
  metrics file, or those three cells should read `missing-measurement`. Until upstream decides, the
  test suite pins the actual behaviour *and* pins the upstream table, so the gap cannot sit there
  quietly.
- `xamlfit resources <dir>` audits string tables on their own: no XAML, no font metrics, only `.resx`.
  It is for the part of a project whose strings are translated but whose screens `check` cannot
  measure — a library with no views, a resource-only project, or screens that are not WPF XAML.
  It is a separate command on purpose: hand such a directory to `check` and the answer is exit 3,
  because `check` puts "result not trustworthy" before "any findings" and there was not one
  measurable text slot. That answer is correct and this release does not weaken it.

  The rules are the ones `check` already applies to string tables, plus one that only makes sense
  here:

  | the string table | result | severity |
  |---|---|---|
  | the translation uses an index the source does not have, or a stray `{`/`}` | `placeholder-mismatch` — `String.Format` throws at run time | **fail** |
  | the translation drops an index the source has | `placeholder-mismatch` — that value is never shown | warn |
  | a key has no value in a language | `missing-translation` | warn |
  | a declared language has no file at all in that family | `missing-resource-file` | warn |

  That last one is the reason this is a gate and not a report. `check --culture ja` with no Japanese
  table at all is a usage error (exit 2), which reads as "you ran the tool wrong"; here it is a
  finding about the translation, which is what it is.

  The default gate (`--fail-on fail`) blocks only the mismatch that crashes at run time. A missing
  translation is normal for half of a release cycle, and a gate that is always red gets turned off.

  Exit 3 covers: a listed directory with no readable `.resx`, a family with no neutral/`en-US`/`en`
  source, two files claiming the same language (not resolved by guessing which one WPF would load),
  and nothing to compare at all. There is no `--json` or `--md` for this command yet and the GitHub
  Action does not run it.
- `scripts/verify-shared-format.sh`, in CI: the vendored copy of XamlAudit's shared screen format
  (`schemas/screen.schema.json` and the samples beside it) must stay byte-identical to the upstream
  originals. The vendored copy now also carries the format's colour measurement section.
  `xamlfit screen` (above) is the reader; the samples are what its tests run against. The format
  itself is still **not final**: that needs a second, independently written producer cross-checked
  against static findings (XamlAudit's `docs/screen-data-and-matrix.md`, §1.8), and no producer
  exists yet at all.

### Changed
- **沒宣告 `popupMaxWidth` 的快顯，原因那一句現在說得出下一步**（`WidthResolver`）。原本只寫
  `content-sized host <ContextMenu>`／`popup content (<Button.ToolTip>)`，使用者沒有線索知道
  這一格**查得了**，只是要先宣告一個上界 —— ToolTip 有一條路早就這樣講了（`XamlScanner` 的
  implicit tooltip），選單與 Popup 沒有。ZeroCel 的回報裡標成低優先的就是這一條。
  - ⚠ **判定一個位元都沒動**：照舊 `no-declared-limit`、照舊不擋版、計數一樣。改的只有 `Reason`。
    跟坑 187、XamlA11y 坑 96 同一類：規則抓的東西是對的，講出來的話少了下一步。
  - ⚠ **反面才是這條規則真正的內容**：`ToolBar` 也是「依內容決定大小」，但它放不下的項目會收進
    溢位選單（根本不是裁切），宣告 `popupMaxWidth` 對它毫無作用 —— **錯的指路比沒有指路糟**，
    使用者會去設一個沒有效果的設定然後以為查過了。`A_toolbar_is_not_told_to_declare_a_popup_maximum`
    釘住這一面。
- **共用畫面格式動了，所以這裡的副本跟著動**（上游
  [cornhsu-xaml-audit#19](https://github.com/HSU-YU-MING/cornhsu-xaml-audit/pull/19)）。
  `schemas/screen.schema.json` 與 `samples/shared-screens/expectations.json` 是上游那兩份的逐位元組
  副本，而 `scripts/verify-shared-format.sh`（CI 會跑）拿上游的 `main` 比對 —— 所以這次改**不是選配**：
  上游一合併，四支同時紅。動的是：
  - `text.availableHeight`（新，選填）：`actualWidth` 真正的垂直對應（祖先交集的高）。
    `screenFormatVersion` 維持 **1**（只增選填欄位）。**沒有任何樣本帶它**，所以這支工具讀到的東西
    一個位元都沒變。
  - `requiredWidth`／`actualWidth`／`actualHeight`／`clipped` 補上 `description`（原本一句說明都沒有）。
    ⚠ `actualWidth` 與 `actualHeight` 是一組**假的對仗**：前者是螢幕上看得到多寬（祖先交集），
    後者是文字自己排出來的高 —— 所以 `lineCount` × 行高 **等於**它，那是恆等式，不是兩個數字相減。
  - 情境清單多 `controls[id].textContrast`，同一格在畫面資料裡是 **false**，匯出端不能自己宣告豁免。
    **這支工具還沒讀它。**
- **漂移把關現在盯第三個檔**：`schemas/scenario.schema.json`（上游新增，情境清單自己的綱要，
  `scenarioFormatVersion` 1）。上游刻意把這個缺口留著 —— 補它要同時改四支的腳本，跟抄新綱要是同一次工，
  也就是這一次。變異驗過：弄壞本機那份副本，把關剛好報一筆 DRIFT。
- **The SARIF rule list and `--rules` are now one table** (`Analysis.Rules.Catalogue`). It used to
  live inside `ToSarif`; a second copy for the new catalogue would have drifted, and SARIF goes to
  GitHub's Security tab where nobody compares it against the CLI's output. Tests tie the two together
  and assert that the kinds declared to SARIF are exactly the ones its results can contain — declaring
  more would list rules that never produce a result, declaring fewer would emit an undeclared
  `ruleId`, which is invalid SARIF. The six existing rules' ids, names and both descriptions are
  byte-for-byte what they were.
- `scripts/verify-shared-format.sh` now also compares the eight vendored sample recordings, not just
  the schema. `expectations.json` is the one most likely to drift, because it records what all four
  tools should answer and therefore changes when *another* tool makes progress — and when it changes,
  this tool has to re-confirm its own answers.
- The ROADMAP's "explicitly not doing" list now says, in the two places it can be misread, that
  reading recorded measurements is not running the app, and that `xamlfit screen` is **not** Avalonia
  support even when the recording came from an Avalonia app: the widths were measured on the
  exporter's platform, while this tool recomputes with WPF's font-fallback and Display-mode rules.
  Avalonia `.axaml` is still reported as not checked.
- Pushing a release tag now creates the GitHub Release as well, instead of leaving it to be filled
  in by hand afterwards.

### Fixed
- **畫面量測入口不再把「換行又沒被切」當成通過。** 以前那種控制項算一筆判定過關；現在走
  `unverified-height`（計數、不擋門），因為那個「通過」是假的。

  **怎麼知道是假的**：拿真的 WPF 量（新的 `LayoutOracle --vertical`，9 案）—— 宣告
  `Height="40"` 的 TextBlock 文字排 8 行，`DesiredSize` 是 40 而 **`ActualHeight` 是 121.92**
  （整段文字的高度），glyph 一個都沒少，也就是 **`clipped` 是 false 而字掉在框外面**；
  外層會裁的話整段看不見。「沒被切」完全不代表放得下 —— 跟單行溢出（坑 72）是同一回事。

  ⚠ **沒有改成自己算**：`lineCount × 行高 == actualHeight` 是恆等式（實測每一案都相等，
  因為 `actualHeight` 就是文字自己的高度，不是框的高度），相減永遠得到 0。要判垂直得先有
  「祖先交集的可見高度」，而共用格式只有水平的那一個（`actualWidth`）。補那個欄位是上游
  （`cornhsu-xaml-audit` 加兩支產出端）的工作，這個 repo 改不了。

  **升級必做**：這個入口的 `decided` 會下降、`unverified-height` 會出現，而且整個畫面都是
  換行文字時 `decided` 可能變 0 → exit 3（結果不可信）。那是正確的答案：以前的綠燈是
  「沒看就說沒問題」。靜態入口（`check`）一個字都沒變。
- **`vertical-clip` 的說明文案照實測改寫。** 原本寫「所以尾巴被裁掉」—— 實際上只有同時開
  `TextTrimming` 時 WPF 才真的裁（語料裡 91 個宣告高度的換行元素只有 35 個是），其餘 56 個是
  溢出，字照畫、看不看得見取決於祖先會不會裁。判定與嚴重度沒變，**baseline 不受影響**。
- **Text in a bold control was measured too narrow by 0.02 em for every emoji in it**, which could report a
  perfectly good screen recording as `result not trustworthy` (exit 3). Emoji fonts on Windows
  (`Segoe UI Emoji`, `Segoe UI Symbol`, `Segoe MDL2 Assets`) ship **Regular only**; when the element asks for
  bold, WPF does not give up — it synthesises the bold and widens every glyph's advance by 0.02 em. The metrics
  file holds the Regular numbers, so this tool came out 0.02 em short per emoji. Buttons are the common case:
  button text is usually SemiBold, and two emoji at 16 pt is 0.64 DIP, over the 0.5 default tolerance. A false
  alarm, and false alarms get gates switched off.

  Measured on WPF, 2026-12-10: the threshold is a **requested weight of 550** (500 does not widen, 550 does), the
  widening is **per glyph** (`✓✓✓` is 3 × 0.02 em, a surrogate pair counts as one), and it is **exactly 0.02 em at
  all 11 sizes from 8 to 72 DIP**. It is a property of the face, not of fallback: using those fonts directly as the
  element's own font widens the same way. The earlier guess — that WPF draws colour emoji (COLR/CBDT) with advances
  that differ from `hmtx` — was wrong, and the measurement that refutes it is in `docs/校準紀錄.md`:
  `FormattedText` (Ideal) and `TextBlock.DesiredSize` both agree with the metrics table to within 0.003 DIP.

  *`TextFormattingMode="Display"` now says it cannot measure such a run rather than guessing: how the widening
  interacts with pixel-grid rounding has not been measured. The widening has only been measured on 2048-unit faces.
  A declared font that has Regular only, with a bold element, still measures as "not measurable" — that path is
  unchanged.*
- `screen` printed the same measurement two ways: `needs 97.494140625` on a clipped finding and `needs 97.49` on an
  overflow one, because one path rounded when it built the record and the other did not. Both records now carry the
  recomputed width unrounded and the console formats it, so the two lines of one report agree. Found by feeding the
  command its first real recording from an exporter (XamlA11y's `uiaoracle export-screen --text`).

### Documentation
- What the boundary actually is: **who runs the application, not where the data comes from.**
  XamlFit never starts, drives or injects anything into an application. A second entry that reads
  measurements exported by somebody else's tests does not break that, which is why the shared format
  can live here at all. Same wording in all four tools.
- The font-metrics licensing question, and Monotype's three replies — the five questions are still
  unanswered. This is the open item in front of 1.0.0, not a code change.
- README links to XamlA11y and to running all four tools together; the Action examples use
  `actions/checkout@v7` (v4 warns about Node 20 going out of support).

## [0.13.1] - 2026-11-24

**Upgrading**: only the GitHub Action changed; the tool gives the same results as 0.13.0.
If your workflow writes `root` in one of the ways below, or your XAML is in a folder whose name
needs encoding, code scanning alerts move to the right file: expect the ones at the old path to close and new ones
to open.

### Fixed

- **PR annotations and code scanning locations for more ways of writing `root`** (GitHub Action). The finding's
  path is relative to `root`, and the action puts the repository part in front of it. That part was wrong when
  `root` was an absolute path (`${{ github.workspace }}/src`), contained `..` (`../src` with a
  `working-directory`) or used backslashes (`src\App`), and when `working-directory` was an absolute path: the
  annotation and the code scanning alert then pointed at a file that does not exist, with no error.
- **Paths in the uploaded SARIF are URI-encoded** (GitHub Action): a folder such as `My App` is now
  `My%20App`. The CLI's own `--sarif` file did not change.

## [0.13.0] - 2026-11-24

**Upgrading**: a style that sets an attached property named like one of the element's own
(`hc:IconElement.Width`, `hc:TitleElement.Padding`, `materialDesign:HintAssist.FontFamily`) no longer
changes the element's own width, padding or font. Overflows reported against such a width go away, and
sites where the attached value had replaced the real one can report new ones. A template that binds to
an attached property nobody sets (`Width="{TemplateBinding hc:IconElement.Width}"`) is now blocked, where
before the property was treated as absent: its default is in code this tool does not read.

Styles that put their setters in `<Style.Setters>` now count: such a style used to be read as setting
nothing, so a site it makes narrower or whose font it enlarges can report an overflow it did not before,
and one whose template it replaces is measured through that template or blocked.

None of the 17 public projects and 3 apps in the corpus changed, so expect a difference only if your own
styles do one of these.

`xamlfit-ignore` comments: the comment has to **start** with `xamlfit-ignore` (or another tool's
`xaml…-ignore`, see below). `<!-- TODO xamlfit-ignore: x -->` used to suppress and no longer does. Nor does
an ignore with text between it and the element (`<!-- xamlfit-ignore: x -->text<Run …/>`): it is listed with
the ignores that were not applied. In the other direction, an ignore that had no effect because another comment stood between it and the element
now suppresses.

### Fixed

- **An attached property in a style is no longer read as the element's own property.** Only the last part
  of a `Setter`'s `Property` was kept, so `<Setter Property="local:IconElement.Width" Value="12"/>` became
  `Width="12"`, and a TextBlock with that style was reported as an overflow with 12 px available. The other direction
  is worse: an attached `Padding`, `Margin` or `Width` after the real one replaced it and could make the
  available width too large. The owner is now dropped only when it is a WPF element type
  (`Control.FontSize`, `FrameworkElement.Width`, `TextElement.FontSize`,
  `ScrollViewer.VerticalScrollBarVisibility`) or the style's own `TargetType`. Any other owner stays part
  of the name. LayoutOracle has fourteen new cases ("attached setter:").
- **`{TemplateBinding owner.property}` uses the same names.** `{TemplateBinding hc:IconElement.Width}` read
  the control's own `Width`. It now reads the attached property, from the style or from the element
  (`hc:IconElement.Width="40"`). A template that sets `TextElement.FontFamily` from another property is no
  longer taken for the control's own font.
- **Setters inside `<Style.Setters>` are read.** Only setters written directly in `<Style>` were, so a
  `Width`, `Margin`, font or `Template` in the long form was missed. LayoutOracle has five new cases.
- **A prefixed property in a `TabStripPlacement` trigger no longer crashes the tool.** `<Setter
  Property="hc:IconElement.Width" TargetName="…"/>` in a TabControl template ended with an unhandled
  exception. `Border.Padding` in such a trigger was ignored, which made the content area too wide; it is the
  element's own `Padding`. A name the tool cannot read blocks the site. LayoutOracle has five new cases.
- **`xamlfit-ignore` works when another tool's ignore is stacked on the same element.** Only the comment
  nearest to the element was looked at, so in `<!-- xamlfit-ignore: f --><!-- xamlcontrast-ignore: c -->`
  the first one did nothing. Other comments are now skipped; another element still ends the search, and so
  does a commented-out one (`<!-- <TextBlock …/> -->`) or text: the ignore before it was for that, so it does
  not move on to the next element and is listed with the ignores that were not applied. The nearest
  `xamlfit-ignore` decides; one without a reason is reported, also with another comment after it. One
  comment can also hold several (`<!-- xamlcontrast-ignore: c; xamlfit-ignore: f -->`), and each reason ends
  where the next tool's begins.

## [0.12.0] - 2026-11-19

**Upgrading**: pages drawn by a `DataTemplate DataType=…` (the MVVM "view model picks the view" pattern) are
now measured at the place that draws them, so sites that were "in a template" get a width. Kindling's
resolution went from 72.9% to 78.8% (16 sites); a site next to an element of unknown width can now be
blocked where it was "no declared limit", because the walk reaches the window's width.

### Fixed (report 5, ZeroCel Studio)

- **A page placed by a typed `DataTemplate` gets the width of the `ContentControl` that shows it.**
  ZeroCel Studio's five pages are `<DataTemplate DataType="{x:Type vm:IntakeViewModel}"><views:IntakeView/></DataTemplate>`
  in `Window.Resources`, shown by `<ContentControl Content="{Binding CurrentPage}"/>`; 89 of 128 sites
  stopped at the template and the resolution was 44.2%. When exactly one element in the same resource
  scope could draw the template (a `ContentControl` or `ContentPresenter` with a bound `Content` and
  no template of its own, and no bound list without an `ItemTemplate`), the width is resolved from
  there. Two or more candidates, none, or a typed template in the application's resources: still "in a
  template", and the reason says how many were found. LayoutOracle `--wrap` has three new cases.

### Fixed (report 4, re-check on 0.11.0)

- **A content template's `TextBlock` takes its font from the application's implicit `TextBlock` style.**
  0.11.0 blocked every such template once any style set a font: ZeroCel's App.xaml sets a fixed
  `FontFamily="Segoe UI"` on all TextBlocks, and 32 sites went from measured to blocked. A fixed value is
  now used; a binding, a dynamic resource or conflicting definitions still block, and so do `Margin`,
  `Padding` and widths. Implicit styles in a window's or a Grid's own resources do not reach into the
  template: LayoutOracle measured both (WPF keeps the control's font), and the application-level one
  does apply (WPF wraps to five lines at the style's size).

## [0.11.0] - 2026-11-19

**Upgrading**: a control whose string content is drawn by a `ContentTemplate` or `HeaderTemplate` is now
measured through that template. A template that is a single `TextBlock Text="{Binding}"` gives the site
that TextBlock's wrapping and trimming. Any other template (an icon next to the text, its own font,
`Margin` or binding, a `…TemplateSelector`, a key defined in more than one place) makes the site
unmeasurable, where before the template was ignored and the text measured as if it were not there.
None of the five projects in the self-check has such a site, so their numbers are unchanged.

### Fixed (report 4, ZeroCel)

- **A wrapping content template is no longer measured as one line.** ZeroCel's buttons and check boxes
  use a shared `<DataTemplate><TextBlock Text="{Binding}" TextWrapping="Wrap"/></DataTemplate>` so that
  longer translations wrap to two lines. `check --pseudo` reported 23 of them as overflows. The text now
  wraps at the control's content width, the same width a plain `Content` gets; in a horizontal
  `StackPanel` without a width it still does not wrap. LayoutOracle `--wrap` has seven new cases
  (Button in a star column, with `Padding`, aligned left, `Width` in a horizontal stack, CheckBox), and
  WPF's line counts match.

## [0.10.1] - 2026-11-19

### Fixed

- **`budget` no longer deducts both of two neighbours that are never shown together.** With
  `visibilityConverters` declared, `check` already measured each site against only the neighbours
  that can be on screen with it, but `budget` deducts the whole row, and there both groups were
  still deducted. Neighbours bound to the same property are now split into a "shown when true" group
  and a "shown when false" group, and only the wider group is deducted. ZeroCel's batch export: the
  first CheckBox in the row had 11.0 DIP after a 305 DIP deduction (report 3, re-check on 0.10.0).

## [0.10.0] - 2026-11-19

**Upgrading**: a text element that has an `x:Name` and no text in the XAML now has an unknown width
(its text is filled by code), so sites sharing a row with it are blocked instead of measured: Cornea's
resolution went from 100% to 98.3%. Some sites that were blocked by such a neighbour are now
`in-template`, because the walk reaches the template that places them.

### Fixed (report 3, ZeroCel with `assumeWindowMinWidth`)

- **A label filled by code is no longer measured as empty.** ZeroCel's split view docks a `TextBlock
  x:Name="ZoomText"` with no text to the right of four buttons; code fills it with "25%". Measured as
  0 px, the buttons had 28 px too many, and "實際大小", clipped on screen, passed.
- **A site next to an element of unknown width keeps an upper bound.** Only the neighbour's `Margin`
  and `MinWidth` are deducted. `budget` still counts the site as blocked; `check` reports it when the
  text does not fit even that ("鏡像檢視", entirely outside the window, is still reported) and lists
  the rest as not judged instead of passing them.
- **`budget` no longer says "the siblings before it" for the first control in a row.** It deducts the
  whole row, so it now says "the other controls in the same row".
- **A trimmed window title lists the room at each scaling** ("46 at 100%, 48 at 125%…"), so the
  report can be checked at the scaling it names. ZeroCel's 48 px title fits at 125% and is cut at 100%.

### Added

- **`visibilityConverters`** (config): the bound value that makes each converter show its element,
  such as `{ "BoolToVis": true, "InverseBoolToVis": false }`. Two elements in the same row bound to
  the same property through opposite converters are never shown together, so one is not deducted from
  the other. ZeroCel's batch export lost the width of the hidden one, and a false overflow, to that: "跟隨各 .zcel 內設定" and the box with
  "1–60，僅整數" share `UseOverrideFps`. WPF's `BooleanToVisibilityConverter` is recognised without
  an entry; a binding with a `ConverterParameter` or another source is not trusted.
- The note on a finding that assumes a scroll bar now names `hiddenScrollBars`.

### Checked

- `LayoutOracle`, `--check` and the five themes: unchanged, 0 over-estimates. ScreenToGif, Playnite,
  QuillNest, Cornea and Kindling report the same findings as 0.9.0.

## [0.9.0] - 2026-11-19

### Added

- **`windowTitleBar: "windows11"`** (config): standard window titles are checked against the Windows 11
  title bar instead of being listed as `drawn-by-windows`. It was measured on one Windows 11 machine at
  100%, 125%, 150% and 175% with window widths 300, 400, 550 and 800, by comparing captures of the
  title bar (`prototype/TitleBar`), taking the largest loss for each kind of window: 194 DIP for
  `SingleBorderWindow` with `CanResize`, `CanMinimize` or `CanResizeWithGrip`, 96 with `NoResize`, 200
  for `ThreeDBorderWindow` with `CanResize`, 76 for `ToolWindow`. Other combinations stay
  `drawn-by-windows`. A title that does not fit is `trimmed`, because Windows shortens it with an
  ellipsis.
- Titles are measured in Segoe UI 12 with linear widths. Windows 11 does not use the system caption
  font (Microsoft JhengHei UI on the machine measured) and does not use GDI hinting (7 to 9 DIP wider);
  22 drawn strings, Latin, Cyrillic, Greek and accented, came within 1 DIP of the linear widths. CJK
  ideographs, CJK punctuation and full-width forms count as 1 em each (a six-character Chinese title
  drew at 70.4 to 72 DIP, which is 6 x 12, at all four scalings). Other characters Segoe UI lacks are
  not measurable: Windows fills them with its own font linking, not WPF's fallback table.

### Checked

- The fifth source-language overflow in ScreenToGif is real as well: the resize panel's
  scaling-quality drop-down shows 224 px of "Nearest neighbor • Lower quality and faster", which needs
  244.6 (drawn in WPF with the panel inlined into the editor window). The README listed four.
- With `windowTitleBar` declared, ScreenToGif, Playnite, QuillNest, Cornea and Kindling report the
  same findings as before: every measured title fits.

## [0.8.0] - 2026-11-19

**Upgrading**: text inside an `Expander` whose `ExpandDirection` is `Left` or `Right` is now measured
with WPF's default template, so sites that were unmeasurable can now pass or fail.

### Added

- **Expanders with the header on the side.** WPF's default template puts the header in a column beside
  the content, not rotated: that column is the wider of the header and the 19-wide arrow, plus 2 and
  the left and right `Padding`, and the content loses its `Padding` once more. A string header is
  measured in the expander's font, an element header with its margin. A `HeaderTemplate`, a bound
  header, a project template or an external theme stays not measurable. `LayoutOracle` gained seven
  cases (font sizes 12 and 20, both sides, a one-letter header, padding, an element header).

### Checked

- An `Expander` template of your own that draws the header in a `ToggleButton` was already measured
  correctly; `LayoutOracle` now has three such cases. No `Expander` site in ScreenToGif or Playnite
  was blocked.
- Window titles stay `drawn-by-windows`. The title bar was measured on one machine at 125% (see the
  roadmap), but its sizes in DIPs change with the display scaling, and one scaling is not enough to
  avoid over-estimating at the others.

## [0.7.0] - 2026-11-19

**Upgrading**: the action installs the tool into its own folder instead of globally, so it no longer
fails when the tool is already installed or the action runs twice in a job. `check` and `budget` now
list tooltips, watermarks and window titles, which were not seen at all before. They add sites but
no failures unless `popupMaxWidth` is declared or a measured watermark does not fit; a hard-coded
tooltip, watermark or window title in a project with translations is now a `hard-coded-text` (info).
The JSON summary gains `drawnByWindowsSites`, and the budget CSV a `drawn-by-windows` status.

### Added

- **`export-fonts` action input** (Windows runners): exports the named families from the runner's own
  fonts, checks with them and deletes the file before anything is uploaded, so a public repository
  never commits or publishes numbers derived from Windows fonts. Refused on Linux and together with
  `metrics`. CI runs it on `windows-latest` against a Segoe UI sample: the runner measured the German
  "Save" at 83.57 px, the same as a Windows 11 desktop.
- **Tooltips** (`ToolTip="…"`, or plain text in `<X.ToolTip>`): a site with no width bound unless
  `popupMaxWidth` is declared, then that minus the tooltip's 14. Measured in WPF: a tooltip, a
  context menu and its items use the system font at 12, not the owner's font; text inside
  `<X.ToolTip>` and `<X.ContextMenu>` no longer inherits the window's font.
- **Watermarks and hints**, where they were measured in real windows (`LayoutOracle --watermark`):
  MahApps 2.4 `TextBoxHelper.Watermark` on a `TextBox` (box width − 10, `Padding` ignored),
  MaterialDesign 5.3 `HintAssist.Hint` on a `TextBox` (box width − its `Padding`), WPF-UI 4.3
  `ui:TextBox PlaceholderText` (box width − 21.6). Other libraries, controls, a set `BorderThickness`
  or another style are listed and not measurable (HandyControl's plain `TextBox` does not draw
  `InfoElement.Placeholder` at all).
- **Window titles**: a standard WPF window's `Title` is a `drawn-by-windows` site. Windows draws
  it and shortens it with an ellipsis; the title bar is not modelled. It is not counted in the
  resolution, because no project can make it measurable. `WindowStyle="None"`, `WindowChrome` and
  third-party windows draw their own titles and are not listed.

### Changed

- **`ListBox`, `ListView` and `ItemsControl` templates** of your own are read instead of given up on:
  the chrome is what lies between the edge and the template's `ItemsPresenter`, and a list still
  scrolls the way its `ScrollViewer.*` settings say. A template whose `ScrollViewer` fixes its own
  bars, or lays items out in an `IsItemsHost` panel, is not measurable. `LayoutOracle` gained ten
  such cases (0 over-estimates). `TreeView` and `DataGrid` templates are still not read.
- The action installs the tool with `--tool-path` and strips the CR that Windows' `jq` adds to
  annotations.

### Checked

- ScreenToGif, Playnite, QuillNest, Cornea and Kindling in `--source-only`: the same findings and the
  same resolution as 0.6.0.
- Following `MergedDictionaries` to drop unused dictionaries (on the roadmap) is not done: no site in
  those five projects was blocked by conflicting definitions, and Playnite loads theme dictionaries
  from folders at run time, so an unmerged file is not an unused one.

## [0.6.0] - 2026-11-19

**Upgrading**: `fonts export` without `--family` no longer exports Segoe UI Variable; name it with
`--family "Segoe UI Variable"` if you decide to. Files exported before keep working and keep the
full list of installed families; export again to trim it.

### Changed

- **Segoe UI Variable is not exported unless named.** Microsoft's font FAQ says it is not available
  for licensing or use outside Microsoft products. An export that skips it says so and how to
  include it.
- **The metrics file lists only the installed families that name resolution needs**: the exported
  families and installed families whose names begin with one of them. It used to list every family
  on the machine that ran the export, which said more about that machine than the check needs.
  Resolving a name gives the same answer with either list (tested).
- `fonts export` ends with a reminder that the numbers come from fonts licensed to that machine,
  pointing at the README before the file goes into a public repository.

### Documentation

- README: **Font metrics and licensing**. What is known (nothing has been ruled either way), what
  to do with a private and a public repository, and how to generate the file in CI instead of
  committing it. GitHub's `windows-2022` and `windows-2025` runners were checked: they have the
  common families, their widths match a Windows 11 desktop export for every character compared, and
  their Segoe UI covers slightly fewer code points.
- THIRD-PARTY-NOTICES lists everything the metrics file holds, and RELEASING.md no longer says the
  package ships metrics.
- `scripts/verify-readme-facts.sh` also checks the tool version in the README's CI install example.

## [0.5.0] - 2026-11-19

**Upgrading**: `check` reports three new kinds when there are translations. Only one can fail the
build with the default gate: a translation whose `{n}` index the source does not have, or with a
stray brace, which makes `String.Format` throw. Missing translations are `warn` (they block with
`--fail-on warn`), hard-coded text is `info`. If a baseline should absorb what is already there,
review the report and run `--write-baseline`. The action now posts a PR comment by default: give
the job `pull-requests: write`, or set `comment: false`.

### Added

- **Translation completeness** (report 2 follow-up): with translations, `check` looks at every key
  in the string tables, not only those the XAML refers to. `placeholder-mismatch`: the source is a
  composite format string and the translation uses an index the source does not have or has an
  unescaped brace (**fail**: `String.Format` throws `FormatException`), or drops one of the source's
  indices (warn: that value is not shown). `missing-translation` (warn): the source has the key and
  a language does not, so WPF shows the source text; it points at the key's line in the source
  `.resx`. `hard-coded-text` (info): literal text in the XAML of a project that has translations.
  The source is the neutral table, else `en-US`/`en`; a language split across several files is one
  table. These findings have no pixel values (the JSON leaves `limitPx`/`actualPx` out), go into
  SARIF as their own rules (`hard-coded-text` is left out, like `reflow`) and into the baseline
  like the others. Not run with `--source-only` or `--pseudo`. The demo has one of each.
- **`--md <path>`**: a Markdown report for a PR comment, with what the tool could not see first
  (cultures not checked, files that failed to parse, measurements not judged). Every string from
  the repository is in a code span, so a key, a path or a translation cannot become a link or an
  @mention.
- **Action input `comment`** (default `true`): posts the Markdown report as one PR comment and
  updates it on later runs (same step as the XamlContrast action). The report artifact now holds
  the Markdown too. The CI `action` job runs the action with this branch's CLI from a local feed.

## [0.4.0] - 2026-11-19

**Upgrading**: the GitHub Action's inputs changed; the CLI did not. `sarif` is now a switch
(`true` uploads to code scanning from inside the action, so drop your own `upload-sarif` step)
and `json` is gone: the JSON report is uploaded as a workflow artifact (`upload-report`,
`artifact-name`). The action installs .NET itself, so the `setup-dotnet` step before it can go.

### Changed

- **The GitHub Action has the same shape as the XamlContrast action** (report 2 follow-up, on the
  way to one action for the three XAML tools): inputs are validated before anything is installed
  (a bad value exits 2 and names the input; paths starting with `-` and values with line breaks
  are refused), the tool's output is wrapped in `::stop-commands::` because the XAML and `.resx`
  strings it prints are untrusted input, every finding is annotated on its line in the PR
  (`fail` → error, `warn` → warning, `info` → notice), SARIF paths are made repo-relative and
  uploaded to code scanning by the action, the JSON report is uploaded as an artifact, and the
  job fails only in the last step, so a red PR still shows the whole report. New inputs:
  `working-directory`, `config`, `upload-report`, `artifact-name`; `fail-on` and `min-coverage`
  now default to the config file's values. All third-party actions are pinned to commit SHAs.

## [0.3.0] - 2026-11-18

Follow-ups from the ZeroCel trial (report 2 §3-2, §3-3). Only additions: a user control now gets a width from the file that places it (no config), and two new config keys that are off unless declared. Findings can appear in user-control sites that previously had no declared limit.

### Added

- **A `UserControl` now takes its width from where it is placed.** 351 sites in ZeroCel had "no
  width bound found up to the root": the root was a user control, and the walk stopped there
  although the main window that places it is 1280 wide. The resolver now continues from the
  `<views:Name/>` element in the placing file (the same `x:Class` match the font inheritance uses),
  through nested user controls up to a window. Placed in several files, the narrowest bound
  wins; a placement that cannot be resolved blocks the site. The report names the placing file
  and line. Nothing is declared: this is read from the XAML.
- **`assumeWindowMinWidth`** (config) / `--assume-window-min-width`: a resizable window with a
  literal `MinWidth` is bounded by it instead of `Width`, so the check answers "does it fit when
  the window is as small as it gets". Off by default; the bound source says `MinWidth (assumed…)`.
  Windows with `ResizeMode="NoResize"`/`CanMinimize`, without `MinWidth`, or with `SizeToContent`
  are unchanged. Verified against WPF with the window shrunk to its MinWidth (`LayoutOracle`
  "minwidth:" cases).
- **`popupMaxWidth`** (config) / `--popup-max-width <n>`: the widest a popup may grow. Popups
  (`ContextMenu`, `ToolTip`, `Popup`, the submenu a `MenuItem` opens) size to their content and
  never clip, so they are not checked unless you declare this; then text in them is held to it
  minus the popup chrome measured in a real window (`LayoutOracle --popups`: ContextMenu 13,
  ToolTip 14, submenu 6, Popup 0; the entries are in `control-chrome.json`). Menu-bar items are
  unaffected. Findings say the limit is declared.

## [0.2.0] - 2026-11-18

Both changes come from a first external trial (ZeroCel, a WPF app with 35 XAML files; reports 1 and 2, 2026-11-18).

**Upgrading**: measurement semantics changed, so findings can move. A `TextBlock` with its own
`Width`/`MaxWidth` inside a horizontal `StackPanel` or an `Auto` column is no longer reported as
overflowing when it wraps; a text element whose own `Width` is wider than the column or row that
holds it is now reported as overflow instead of reflow; and sites in user controls that were
blocked as "windows in this project set different FontFamily values" are now measured when the
XAML places the control in one window. If a baseline hides findings in those sites, refresh it
with `--write-baseline` after reviewing the new report. Nothing else (CLI, config, report
schema, baseline keys) changed.

### Fixed

- **A text element with its own `Width` or `MaxWidth` inside a horizontal `StackPanel`, an `Auto`
  column or a `WrapPanel` was judged as if `TextWrapping` had no effect** (report 1: a
  `TextBlock Width="120" TextWrapping="Wrap"` was the project's only `fail overflow`, 72 px
  over). WPF clamps the available width to the element's own `Width`/`MaxWidth` before
  measuring, so the text wraps there even when the panel offers unlimited width. The tool now
  keeps the wrapping width separately from the visible width: wrapping happens at the first
  definite bound above the text (its own `Width`, a container's `Width`, a fixed or solved
  column), and only what the outer layout clips is reported — a `Width="300"` TextBlock in a
  100 px column wraps at 300 and loses 200 of every line, which was previously reported as a
  harmless reflow. `LayoutOracle --wrap` compares line counts with real WPF for these cases.

### Changed

- **A `UserControl` now takes its inherited font from the window that actually places it**
  (report 2 §2: the main window set no font, two dialogs set `Segoe UI`, and 100 sites in three
  user controls placed only in the main window were blocked as "windows disagree"). The tool
  matches the root's `x:Class` with `<views:Name/>` elements, follows nested user controls
  up to a window and reads the value at the placing element. Placed in windows that disagree,
  in a resource dictionary, or circularly, the value stays unknown and the reason names the
  files. A control no XAML file places falls back to the windows' consensus as before.
- **`fonts export --family` says which fallback families it left out** (report 2 §1: six
  families were exported, `✦` and `✕` were drawn by Segoe UI Symbol and 16 measurements were
  not possible). It names Segoe UI Symbol / Segoe UI Emoji when they are installed but not
  listed, and counts the other families WPF falls back to.

## [0.1.0] - 2026-11-17

First release. The entries below describe the implementation as it stands
after a from-scratch audit (`docs/M6-全面重讀.md`), which replaced several earlier behaviours
that over-estimated the available width.

### Added

- **GitHub Action inputs `version` and `sarif`**: pin the tool version the action installs (it
  installed the latest, so a new release could change an untouched build) and write SARIF for
  code scanning. The path is now passed after `--`, and `check`/`budget` accept `--` to end the
  options, so a folder named like a flag is scanned rather than parsed.

- **`xamlfit fonts export`** — extracts advance widths from font files into
  `xamlfit.fonts.json`. Pure managed code, no native dependencies. The file contains numbers
  only: no glyph outlines, no font software. Family names are taken in English, with other
  languages kept as aliases; legacy family names (`Segoe UI Semibold`) and variable fonts are
  recorded.
- **`xamlfit budget`** — exports a per-string pixel budget for translators, as CSV or JSON.
  The budget is the site where the string runs out of room first, and the report names it.
  `--sites` writes one row per text site with the reason it is blocked.
- **`xamlfit check`** — measures real translations against each site and fails CI.
  Translations come from `.resx` and from XAML string dictionaries
  (`<sys:String x:Key>` with `{DynamicResource}`), which are discovered automatically.
  The source language is checked too. `--source-only` needs no translations; `--pseudo`
  simulates expansion and never fails a build.
- Each culture is laid out with its own strings and its own default UI font: a row of
  translated buttons shares its width, and WPF's default font follows the Windows display
  language.
- **Chrome from the project's own templates.** When a control's `ControlTemplate` is replaced
  inside the project, its horizontal chrome is computed from that template instead of being
  assumed or given up on.
- `Auto` / `*` Grid column solving, with `MinWidth`/`MaxWidth` redistribution; horizontal
  `StackPanel`, `DockPanel`, `UniformGrid`, `WrapPanel`, `BulletDecorator`; window frames;
  header chrome for `GroupBox`, `Expander` and column headers.
- Things the tool cannot see are declared in `xamlfit.config.json`: `chrome`, `treatAs`,
  `absentFonts`, `sourceCulture`, `defaultFontByCulture`, `elementLanguage`,
  `assumeDefaultTheme`. Every run lists the controls whose chrome it could not determine.
- Characters the requested font cannot draw are measured with the font WPF would use: another
  face of the same family first, then WPF's own composite fallback table
  (`data/font-fallback.json`, from dotnet/wpf, MIT), chosen by the element's `Language`.
- `Run`s are measured line by line instead of given up on, and project header styles for
  `DataGridColumnHeader` that keep the template are understood (Padding replaces the
  template's own 5,0,5,0 unless all zero; BorderThickness does not count). The header's font
  comes from the header style or the grid, not from the column.
- `gridPanels` in `xamlfit.config.json`: declare a Grid subclass that generates its columns
  from properties (Playnite's GridEx). Never built in: another project's class with the same
  name may lay out differently.
- A `Width="0"` panel opened by a storyboard in the same file takes the smallest non-zero
  literal `To` of the animations that open it (ScreenToGif's editor panel; 21.9% → 40.0%).
- Items of an `ItemsControl`/`ComboBox` with an `ItemTemplate` are drawn through the template,
  so their own text is not measured as written.
- A project ScrollBar style that only replaces the template keeps the system width (WPF's default
  style still sets Width and MinWidth); with `OverridesDefaultStyle` the template's fixed root width
  decides. Playnite 32.9% → 34.3% without configuration, 41.8% with `gridPanels`.
- Templates copied out to compute chrome look up styles from the control's own position, so a
  ScrollBar style in a window's or grid's resources is no longer missed (a 24 px bar was taken as
  the system width: 6.5 px over).
- Tab strips placed beside the content (`TabStripPlacement="Left"`/`"Right"`) in a project's own
  `TabControl` template: the template's `TabStripPlacement` triggers are applied, and the strip is
  measured as its widest tab (header text in each language + the `TabItem` template's header chrome).
  Templates that rearrange in ways that cannot be read statically, and WPF's default template, stay
  unknown at first (see below). Playnite 34.3% → 48.3% without configuration, 55.8% with `gridPanels`.
- WPF's default `TabControl` template with the tab strip beside the content: the strip is the widest
  tab's header plus its left and right `Padding` (6 + 6 by default), plus 2. A tab's `Margin` never
  widens a side strip (WPF's `TabPanel` measures side tabs without their margins), in any template.
- In `check`, a control that overflows a horizontal `StackPanel` keeps its width and is clipped by an
  outer element, so its own right padding, border and margin are cut off rather than taken from the
  text (Playnite's Bulgarian button rows: 5 false alarms gone). Only the right-hand amounts the tool
  can read are forgiven; budgets still keep the whole control on screen.
- Neighbours that used to block a site: a `Canvas` without `Width` (0), a neighbour whose
  `Visibility` is bound (counted as visible — the larger case), a `TextBlock` of `Run`s on one line
  (each in its own font, a space between elements), a control whose content is one element, and a
  child spanning an `Auto` and a star column (WPF never widens the `Auto` column for it).
  Text spanning an `Auto` column can grow until the grid is full.
- `controlWidths` in `xamlfit.config.json`: the widest a control sized at run time ever gets.
- `hiddenScrollBars` in `xamlfit.config.json`: ScrollViewers or lists (by `x:Name`) whose vertical bar never
  shows, so it is not taken off the width (ScreenToGif's editor panel: 28 false alarms → 1).
- `DataGrid` star columns: the grid's width minus its border, an assumed vertical scroll bar unless it is turned
  off, and its other columns, shared by weight and clamped by `MinWidth`. Other columns must be fixed or star —
  a column sized by its cells only has a width at run time.
- A `TextBlock` whose text comes from its own inline style (a setter and triggers) is measured at its widest value.
- A string with no translation in a language is judged in that language's layout (translated
  neighbours, that language's default font): WPF shows the source text there.
- Findings under a project `ScrollViewer` template whose bar is `Auto` say that they assume the bar.
- Playnite 48.3% → 66.2% without configuration (77.5% with `gridPanels`), ScreenToGif 40.0% → 45.1%,
  Kindling 76.0% → 90.7%, QuillNest 98.3% → 99.4%.
- Runs report the files that turn on `UseLayoutRounding`: WPF can shave about one pixel off text
  sized to its content, which XamlFit does not model.
- `check` and `budget` reject each other's options (`check --sites` used to be accepted and
  ignored).
- Console output is UTF-8: translated text was garbled through pipes and in CI on a
  Traditional Chinese Windows.
- Hardening for untrusted input (see `SECURITY.md`): files nested more than 512 elements
  deep are parse errors instead of a hang, and `##vso[` / `##[` CI log commands in scanned
  text are defused.
- Detection of non-WPF XAML (WinUI/UWP, Avalonia, MAUI) and of external themes merged from
  other assemblies; both are reported instead of being measured with the wrong assumptions.
- Baseline (`--baseline` / `--write-baseline`) and `<!-- xamlfit-ignore: reason -->`.
  The reason is required.
- SARIF 2.1.0 output and MSBuild diagnostics (`XF0001`–`XF0003`).
- CSV formula neutralisation by default (`--csv-raw` opts out).
- A deliberately broken demo project with CI count assertions, and a CLI smoke test over
  42 command paths and their exit codes.
- **Kerning.** `fonts export` reads pair kerning from GPOS (`kern` feature, lookup types 2 and 9)
  and it is applied between neighbouring characters drawn by the same face, as WPF does by
  default. `Typography.Kerning="False"` (or bound) is reported as not measurable. Kerning-heavy
  strings used to measure up to 5.7% wide.
- **Hebrew and Thai** are measured by adding advances (they were reported as complex scripts).
- **Arabic, Persian and Urdu.** `fonts export` runs the font's GSUB and GPOS rules (joining forms,
  required ligatures, contextual alternates, kerning on the shaped glyphs) and stores the width of
  every letter form, the change for every pair of adjacent letters per language system
  (default, ARA, FAR, URD), and the change that depends on the two letters before `ے`/`ۓ`.
  Arabic marks take no width; 0–9 in Arabic text are measured both as written and as
  Arabic-Indic digits, the wider winning. Before writing a font's data the exporter checks it
  against its own full shaping on 20,000 random words, leaves out letters that would come out
  narrow, and leaves out the whole font when that would be most of the alphabet (Calibri 6.27).
  Next to an RTL character, kerning against a space or punctuation is only applied when it widens
  (WPF puts them in different runs).
- **Measured control-library themes**: MahApps.Metro 2.4 and MaterialDesignThemes 5.3
  (`MaterialDesign2.Defaults` / `MaterialDesign3.Defaults`), in `data/theme-chrome.json`, measured by
  `prototype/ThemeChrome`. Chrome, explicit-inset behaviour, the font size/weight/family the style
  sets, string casing (MahApps buttons are uppercase, "Square" ones lowercase; `ContentCharacterCasing`
  on the element wins), minimum widths, scroll bar width and fonts forced by the template, for implicit
  and keyed styles; project styles based on theme keys resolve. Applied only when the project's
  package reference (csproj, `Directory.Packages.props`, `packages.config`) has the same major.minor
  and no unmeasured theme shares the scope; otherwise the report says why. NETworkManager: 916 blocked
  sites -> 49.
- **Devanagari and Tamil.** `fonts export` shapes every grapheme cluster with the font's GSUB/GPOS per
  language system (default, Marathi, Hindi, Nepali, Tamil…), with pre-base vowel signs reordered and
  Tamil two-part vowels split, and stores its change from the plain advances; per consonant, the
  smallest change any following consonant produces when they join; and the largest kerning before
  punctuation. Text is measured as the sum of clusters (errs wide). A modifier after a virama, or any
  sequence that is not a cluster, is not measurable. Playnite's Marathi and ScreenToGif's Tamil are now
  judged (not-judged strings 304 -> 4 and 117 -> 1).
- **More Indic scripts**: Bengali, Gurmukhi, Odia, Kannada, Malayalam and Sinhala join Devanagari
  and Tamil, and Gujarati and Telugu with a boundary model: each cluster boundary adds the largest
  widening that cluster or any prefix of it produces before any cluster (WPF kerns across trailing
  marks); Telugu also leaves out joined-consonant narrowing and the obsolete ఴ.
- **Khmer, Myanmar and Tibetan** with the same cluster model (Khmer coeng as virama, register
  shifters before the vowel; Myanmar medials and vowel sequences, boundaries keyed by how a cluster
  ends; Tibetan stacks of up to two subjoined letters, keyed by stack with the widest vowel sign,
  plus the most any mark widens a stack). **Lao** adds advances like Thai. Punctuation of the
  script itself (Tibetan tsheg, danda) now counts as trailing punctuation.
- The export engine applies shaping features in stages and honours lookup flags (glyph classes,
  mark attachment classes, mark filtering sets). Joined consonants keep a separate value for vowel
  signs and nukta forms that narrow less than the bare consonant, are never narrower than the second
  cluster alone, and try a reph on either side; chains of three consonants add the largest chain
  widening seen. Odia measures 3.2% wide on average instead of 5.1%, Kannada 7.1% instead of 8.4%.
  The vocalic-L signs of Odia and Kannada, and a nukta on a letter that already has one, are not
  measurable. Joined consonants are now adjusted per pair
  (the least narrowing over every form of the second consonant), only for the first virama of a chain
  and only for plain consonants; a lone consonant + virama is shaped with halant forms; Sinhala's
  always-visible virama uses every feature. Marathi text measures 1.0% wide on average (was 2.1%).
- **HandyControl 3.5 and WPF-UI 4.3** are measured themes. Controls whose templates round widths to
  device pixels (found by measuring fractional content) get one extra pixel as neighbours.
- **`TextFormattingMode="Display"`** is measured from the font's `hdmx` hinted widths at each pixel size,
  with kerning rounded to whole pixels, at every scaling in the new `displayScales` setting (default
  1, 1.25, 1.5, 1.75, 2), keeping the widest. A pixel size the font does not list is not measurable;
  the report names it. The metrics file stores the hinted widths as differences from the rounded
  linear width. `fonts export --hinted` (Windows) adds GDI's hinted widths for every pixel size from
  8 to 48 px the font's `hdmx` leaves out, after checking GDI picked the same face (name, weight,
  italic, accepting the face's localized names: Traditional Chinese Windows reports 微軟正黑體).
  Faces GDI cannot select are listed. Kerning rounds half a pixel up; a size exactly on half a pixel
  is measured at both pixel sizes, with the widest kerning of either.
- `fonts export --family` skips other faces after reading their names, and exports files in
  parallel: ten families with `--hinted` in 6 minutes instead of 16. Each script and language
  system of a font is shaped in parallel too (Nirmala UI stays around 3 minutes with the extra work below).
- **Indic joins checked exhaustively**, and fixed where that found the previous version narrow:
  every two-consonant join with every vowel sign, nukta and mark found rare joins measured up to 35%
  narrow (Odia ଧ୍ଯି, Malayalam യ്യൢ, Bengali হ্যৃ, Kannada ಜ್ಞು). The export engine does not reorder a
  syllable the way WPF does, so each join is also shaped with a below-base or post-base vowel sign next
  to the base, a pre-base form (Telugu, Malayalam ra) moved to the front before the final stage, and
  Odia's candrabindu on the first consonant, keeping the widest — only for consonants that take
  below-base, post-base or pre-base forms. Telugu now uses joined-consonant narrowing. A chain of
  exactly three consonants adds a value kept per last two consonants (the widest over every first
  one; a separate value when the last carries a nukta; chains through ra or ya keep the widest of their
  kind) instead of one value for every chain: Kannada measures 4.5–5.0% wide on average instead of
  6.3–7.1%, Telugu 3.6–3.7% instead of 8.2%, Marathi 0.4% instead of 0.65%. Telugu's lone length mark
  ౖ and vocalic-L signs, a Khmer robat after anything but the base consonant and a second coeng ro in
  one cluster are not measurable (WPF draws them differently, or with a dotted circle).
- **Mongolian** is measured. `fonts export` runs the font's rules over every letter, pair, three
  basic letters in both genders and 400,000 random words (masculine, feminine and neutral-vowel), and
  keeps the widest width each letter — or each pair the font joins into one ligature — took,
  separately by joining position, vowel harmony, a following variation selector, an adjacent vowel
  separator or narrow no-break space, first syllable or not, whether the letter before is a vowel, and
  the neighbouring letter (a vowel's preceding letter, a consonant's following one); a coarser table
  backs it up. Variation selectors take the joining form of the letter before them, as in HarfBuzz. A
  self-check on 20,000 other words removes letters that come out narrow. Punctuation inside Mongolian
  text is shaped with it (Mongolian Baiti's `rclt` widens 25 marks such as 《 and 「), and the file
  records the wider width.
- **Digits WPF replaces.** Besides Arabic text, WPF always draws 0–9 as native digits when the
  element's language is Burmese, Dzongkha, Nepali (India), Pashto, Sindhi, Kashmiri, Urdu (India),
  Punjabi or Uzbek in Arabic script, Mazanderani or Northern Luri — and not for Khmer, Bengali or
  N'Ko, though .NET lists native digits for them (checked culture by culture against WPF). Both forms
  are measured and the wider one is used; Myanmar Text's ၀ is 17% wider than 0. In Display mode the
  replaced digits are reported as not measurable.
- **Variable fonts** are exported as one face per named instance, under the family names WPF uses
  (`Segoe UI Variable Text`, `Small`, `Display`; the bare `Segoe UI Variable` is not a family to WPF,
  which draws Segoe UI for it), with advance widths from `HVAR` and kerning from the variation deltas
  in `GDEF`. Legacy names such as `Segoe UI Variable Text Semibold` resolve. `--family` accepts either
  the font's family or an instance family. `--hinted` leaves variable fonts out: WPF's Display-mode
  widths for them are not GDI's.
- **Gzipped metrics files**: `fonts export` writes `xamlfit.fonts.json.gz` by default (a 38 MB file
  becomes about 6 MB; `--out xamlfit.fonts.json` writes it uncompressed); every command reads either,
  and when a folder has both, the newer one. Schema version 2 stores an Indic language system's table as its
  differences from the script's default table (about 1 MB less); version 1 files still read.
- **Three-consonant chains keep a value per sign on the last consonant**, and the export engine
  applies the mark-positioning features (`abvm`, `blwm`, `mark`, `mkmk`), where Nirmala UI spaces
  two stacked below-base forms. Average over-estimate on random words: Kannada 2.7–2.9% (was
  4.5–5.0%), Telugu 1.7–1.8% (3.6–3.7%), Odia 1.6–2.0% (3.7–4.3%), Malayalam 1.0% (1.7–1.9%), Khmer
  1.4% (2.5%). A Malayalam pre-base ra after a visible virama is drawn before the second consonant;
  a Khmer vowel sign over a chain is tried with every first consonant (it changes the base's width).
- **Reph only at the start of a syllable**, as WPF applies it: the export engine had turned a ra in
  the middle of a chain into a reph too, so chains with ra in the middle fell back to one maximum. A
  chain that starts with ra (its reph moved to the end) keeps its own value (stored only where it
  differs). Average over-estimate on random words: Kannada 1.8–1.9% (was 2.7–2.9%), Odia 1.5–1.8%
  (1.6–2.0%), Bengali 0.6% (0.8%), Marathi 0.3% (0.4%), Gujarati 1.3% (1.4%); Malayalam 1.1% (1.0%:
  its signed chains are now tried with every first consonant). Exhaustively still ≤ 0.03% narrow.
- **Kerning follows WPF's runs and languages.** The metrics file records which script and language
  system uses each kerning lookup (`kernSystems`, `kernLookupSystems`) and the letters each language
  draws as another glyph (`languageGlyphs`, from `locl`). Kerning applies only within a run of one
  script and only with that script's lookups (Calibri kerned `",` with its Arabic lookups in Latin
  text, 3.6% narrow), uses the element language's system (Segoe UI's Turkish has no "Ta"/"Te"
  kerning), only widens next to a letter the language swaps (Arial's Turkish *i*), and never narrows
  across WPF's 100-character chunks. Older metrics files keep applying every lookup.
- **Combining marks** are drawn with no width; text is also measured composed (NFC) and the wider
  is used; a letter followed by a mark kerns only to widen; a mark the font cannot draw makes the
  text not measurable (WPF draws a missing-glyph box). Decomposed Vietnamese was up to 6% narrow.
- **Checked against WPF**: Russian, Ukrainian, Bulgarian, Serbian, Greek, Turkish and Vietnamese
  (300 real strings each, seven fonts): worst under-estimate 0.03%; Amharic (Ebrima, locale strings
  and 2,000 generated words and sentences): 0.02%, 1.4% wide on average.
- **Hebrew points and cross-font Arabic joins**: Hebrew vowel points take no width and the letter
  before one takes the widest glyph the font composes for it (`markedWidths`; Arial's ע + ִ was 0.55%
  narrow); an Arabic letter joined to one drawn by another font is not measurable (Dubai lacks ؿ;
  measured as joined, 41% narrow).
- **Not measurable instead of guessed**: scripts that need shaping and are not modelled (Javanese,
  Balinese, Adlam, conjoining Hangul jamo…); Nastaliq fonts (cursive attachment on at least 100
  glyphs, mostly anchored away from the edges — inferred, no such font to check; Dubai is not
  affected); Display mode with combining marks or language-swapped letters.
- **Bare three-consonant chains are kept net of the first join**: when the last consonant has no
  sign, the chain value excludes the first two consonants' own join (added back when measuring), plus
  the most a following letter widens the chain; the first consonant had swung chains by 5–15 px.
- **Telugu and Gujarati joins are no longer counted twice**: a two-consonant join added both its join
  value and the boundary widening of its first half (హ్ణ measured 71% wide); after a join, the
  boundary is now the most that join widens before any letter. Average over-estimate on random words:
  Telugu 1.4% (was 1.7–1.8%), Gujarati 1.2% (1.3%), Marathi 0.2% (0.3%), Kannada 1.5–1.7%
  (1.8–1.9%). Exhaustively still ≤ 0.04% narrow.
- **Faster export engine**: each lookup records which glyphs can start it, and positions that cannot
  are skipped; output is byte-identical (Nirmala UI 534 s → 316 s, Myanmar Text 488 s → 108 s alone).
  `XAMLFIT_DEBUG=1 fonts export` prints the time per font file and per script section. With `--hinted`, GDI
  hinting now runs for each font file as soon as its shapes are done (still one file at a time)
  instead of after all of them.
- **Myanmar**: a stacked consonant (ဎ္ဘ) narrows by a value kept per medial or vowel sign on the
  stacked consonant, and a syllable boundary is keyed by the marks of the first cluster instead of its
  last two characters, with every next cluster tried by its first drawn character and its upper marks.
  Generated words 4.2% wide on average (was 7.7%), real Burmese 0.90% (was 0.79%, the price of
  trying more next clusters). The boundary search runs in parallel.
- **Variable fonts in Display mode** are measured: WPF rounds each glyph's linear width instead of
  hinting it (rounded up from 0.485), and the tool rounds kerning toward zero.
- **A family name WPF reads as family plus face name** (`Segoe UI Variable` → Segoe UI,
  `Times New Roman Italic` → italic) resolves the same way, when the metrics file lists the families
  installed where it was exported (`installedFamilies`, written by every new export).

### Verified

- **Text width** against WPF `FormattedText`, 1,652 comparisons including kerning-heavy pairs:
  mean error 0.006%, worst under-estimate 0.025%, worst over-estimate 0.26% (before kerning:
  0.039%, 0.068% and 1.43%).
- **Hebrew, Thai, Arabic, Persian** against `FormattedText` (`prototype/WpfOracle --scripts`):
  820 real translated strings from the test corpus (Hebrew 300, Arabic 300, Persian 200, Thai 20),
  1,000 random Arabic-script words and every letter
  alone and between two others, in Segoe UI, Arial, Tahoma, Courier New, Microsoft Sans Serif and
  Times New Roman (Leelawadee UI and Tahoma for Thai): worst under-estimate 0.05%, in either
  flow direction. Calibri is reported as not measurable.
- **Indic scripts** against `FormattedText` (Nirmala UI; 290 Marathi and 300 Tamil strings, and per
  script every cluster alone, random cluster sequences and conjunct-heavy random words, 4,000–15,000
  per script from `prototype/WpfOracle --indic-gen`): worst under-estimate 0.03%, Tamil 0.22%.
  Every Indic check repeated with an independent second set of generated strings, and exhaustively:
  every two-consonant join with every form of the second consonant, every bare three-consonant chain
  and 20,000 chains with signs, about 2.4 million strings (`XF_GEN_EXHAUSTIVE=1`): worst 0.03%.
  Khmer, Myanmar, Tibetan and Lao against two sets of 3,000 generated words each (Leelawadee UI,
  Myanmar Text, Microsoft Himalaya): 0.02%, 0.02%, 0.04% and 0.02%; Khmer exhaustively (about
  800,000 strings) 0.04%. Real translations: Khmer 1,176 strings (Survey Solutions, SystemTrayMenu),
  Tibetan 879 (SOSpect), Burmese 173 (Discord CustomRP, dotnet-ftps-server): worst under-estimate
  0.02%, 0.04% and 0.01%, on average 0.35%, 0.17% and 0.90% wide. Myanmar's generated words average
  4.2% wide (12% before Myanmar Text's single-adjustment `dist` lookup on ြ, which WPF does not apply,
  was skipped; 7.7% before stacked consonants and boundaries were keyed finer).
- **Mongolian** against `FormattedText` (Mongolian Baiti; `prototype/WpfOracle/gen-mong.js`, three sets
  of 4,000 words and sentences): worst under-estimate 0.04%, about 2.7% wide on average; the 32 strings
  of Windows' mn-Mong locale data: 0.02% and 2.4%; 312 real translations (MonkeyPaste): 0.02% and
  1.45%.
- **Variable fonts** against `FormattedText` (Segoe UI Variable, 15 named instances, 2,415 comparisons):
  mean error 0.016%, worst under-estimate 0.029%, worst over-estimate 0.09%. Display mode: 9,900
  widths over 15 instances, eleven sizes and five scalings, none narrower.
- **Display mode** against `FormattedText` (`prototype/WpfOracle --display` / `--display-check`; 13,200
  widths over ten fonts, eleven sizes, five scalings): with `--hinted`, all 13,200 measurable, 13,036
  exact, none narrower (with `hdmx` alone: 2,781 measurable, the rest reported as not measurable).
- **Themes** against real WPF windows with the theme merged (`prototype/LayoutOracle --theme
  mahapps|md2|md3|handycontrol|wpfui`, 43 cases each, both row semantics): MahApps 42 exact /
  1 conservative, MaterialDesign 2 and 3 41 / 2, HandyControl and WPF-UI 26 / 17, 0 over-estimates,
  0 wrong.
- **Layout** against real off-screen WPF windows, 228 cases: 186 exact, 42 conservative,
  0 over-estimates; with `check`'s row semantics 190 / 38 / 0 (`prototype/LayoutOracle --check`).
- **Real project windows** drawn by WPF with their own themes and translations
  (`prototype/CorpusRender`): Playnite, 6,444 comparisons in every language including Arabic,
  Persian, Hebrew and Marathi — 138 clipped by both, 2 false alarms, **0 missed**, text width within
  ±0.03 px of WPF's where both agree (Devanagari and Tamil err wide); ScreenToGif with the side panel
  declared and Arabic, Hebrew and Tamil measured, 3,540 comparisons — 133 / 2 / **0**. Before Arabic was measured: Playnite
  5,765 comparisons, 130 / 3 / 0; ScreenToGif, 3,043 comparisons including the editor's side panel and
  drop-downs, same font on both sides — 122 clipped by both, 28 false alarms (an assumed scroll
  bar), **0 missed**, and 76 headers that WPF draws 0.5–1.2 px short because of `UseLayoutRounding`
  (English loses up to 0.4 px at the same places; not a translation length issue, not reported). Eleven bugs found this way are fixed (see `docs/M6-全面重讀.md` §2.6), among
  them: rows now share width in document order; side tab strips and project `Window`
  subclasses are no longer over-estimated; characters a font lacks are drawn as WPF draws
  them (other faces of the same family first, then WPF's composite fallback table, chosen by
  the element's `Language`); invisible characters have no width.
- **Window frame and scroll bar widths** per display scaling, from `AdjustWindowRectExForDpi`
  (`prototype/DpiProbe`): the table's 16 / 20 / 17.5 DIP are the maxima across scalings.
- **Globalization-invariant mode** (common on Linux CI): all tests pass, and two full corpus
  runs give identical results.
- **Shipped software**: 984 source-language measurements over ten projects. The only two
  overflows are in the maintainer's app and are real (drawn by WPF).
- 726 unit tests.

### Not verified

- nuget.org installation and Trusted Publishing: 0.1.0 is the first release, so that path runs
  for the first time with this tag. The release steps and the Action's script were rehearsed
  locally. (CI on Linux and Windows runs and passes.)
- The default UI fonts for Japanese, Korean and Simplified Chinese Windows: taken from
  Windows' font configuration, not measured on those systems.
- Text in drop-down lists, data templates and hidden panels: the render harness cannot draw
  it, so those judgements have not been compared against WPF.
