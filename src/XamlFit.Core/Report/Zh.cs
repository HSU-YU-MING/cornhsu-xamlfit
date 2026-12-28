using System.Text.RegularExpressions;

namespace XamlFit.Core.Report;

/// <summary>
/// 繁體中文的對照表。英文是真相源 —— 這裡只放「同一句話的中文怎麼說」。
///
/// ⚠ **JSON、SARIF、MSBuild 診斷、CSV、`--help` 與用法錯誤訊息不經過這裡**（見 <see cref="Lang"/>）：
/// 前四種是給程式讀的，最後兩種是在講旗標本身。
///
/// `@` 是洞：英文與中文的洞數必須一樣（<see cref="Build"/> 會檢查），順序也必須一樣。
/// 洞吃的是數字、鍵名、路徑、語言代號這些**掃描來的東西**，所以一個字都不要動它們。
/// </summary>
public static class Zh
{
    /// <summary>
    /// 一筆 finding 的 `Warning`。它是由 `CheckAnalyzer` 用 `"; "` 串起來的**片段**，
    /// 所以這張表比對的是片段、不是整句（`whole: false`）。
    /// ⚠ 分隔符號含在片段裡（`"; "` → `"；"`），不要事後統一換全形標點 ——
    /// 一句翻一半的時候那會把它弄得更糟，而翻一半這件事由 `ChineseTests` 擋。
    /// </summary>
    private static readonly (string En, string Zh)[] Pieces =
    [
        // CheckAnalyzer 的 warnings
        ("some characters are drawn with WPF's fallback font for them (taken from WPF's own fallback table)",
         "有些字元是用 WPF 替它們挑的後備字型畫的（取自 WPF 自己的後備表）"),

        ("TextWrapping has no effect here: the text is measured with unlimited width (horizontal StackPanel, Auto column or WrapPanel) and nothing between it and that panel sets a Width or MaxWidth",
         "TextWrapping 在這裡沒有作用：這段字是用無限寬度量的（水平 StackPanel、Auto 欄或 WrapPanel），而它跟那個容器之間沒有任何一層設 Width 或 MaxWidth"),

        ("the text wraps at @ px (its own Width/MaxWidth or a container's), but only @ px of each line are visible",
         "這段字在 @ px 換行（它自己的 Width／MaxWidth，或某個容器的），但每一行只看得到 @ px"),

        ("@ px of the line is taken by the text before it in the same TextBlock",
         "同一個 TextBlock 裡排在它前面的字已經用掉這一行的 @ px"),

        ("the limit is the window's MinWidth (assumeWindowMinWidth): the worst case when the window is shrunk, not its initial Width",
         "上界取的是視窗的 MinWidth（assumeWindowMinWidth）：視窗被縮到最小時的最糟情況，不是它一開始的 Width"),

        ("the limit is the declared popupMaxWidth, not a bound in the XAML: popups grow with their content",
         "上界取的是設定裡宣告的 popupMaxWidth，不是 XAML 裡量到的：浮出視窗會跟著內容長大"),

        ("Windows 11 title bar: ", "Windows 11 標題列："),

        ("assumes the vertical scroll bar is visible (declare it in hiddenScrollBars if it never appears)",
         "假設垂直捲軸是看得見的（它從來不出現的話，在 hiddenScrollBars 裡宣告）"),

        ("the available width is what the other strings in the same row leave in this language",
         "可用的寬度是這個語言下同一列其他字串剩給它的"),

        ("@ line(s)", "@ 行"),
        // 高度上界走祖先（1.x）。⚠ 第一句一定要說來源：上界來自祖先時，使用者去那個元素上找 Height 會找不到。
        ("the height limit is @ (@ px), not a Height on the text element itself",
            "高度上界是 @（@ px），不是這個文字元素自己的 Height"),
        ("that element's Padding/BorderThickness is not deducted, so the real budget is smaller than this",
            "那個元素的 Padding／BorderThickness 沒有扣掉，所以實際的預算比這個還小"),
        ("earlier siblings in the same vertical stack also take part of that height, and they are not deducted here",
            "同一疊裡排在前面的兄弟元素也會吃掉那個高度，這裡沒有扣掉它們"),

        ("this language has no translation for it, so WPF shows the source text in this language's layout",
         "這個語言沒有它的翻譯，所以 WPF 會用這個語言的版面顯示原文"),

        ("the real limit is smaller still: it ", "真正的上界還更小：它"),

        // BudgetAnalyzer
        ("wraps freely; only a single word wider than @ px would be cut",
         "可以自由換行；只有單一個詞超過 @ px 才會被切掉"),

        // TranslationCompleteness / ResourceAudit
        // ⚠ 排在下面兩條前面：它整句裡含著「no value in the @ string table」，後面那條先換的話會翻一半
        ("@ more key(s) have no value in the @ string table and are not listed one by one (the report lists at most @ per language and @ in all)",
         "還有 @ 個鍵在 @ 的字串表裡沒有值，沒有一筆一筆列出來（報告每個語言最多列 @ 筆、全部最多 @ 筆）"),
        ("no value in the @ string table, so WPF shows the source text",
         "@ 的字串表裡沒有值，所以 WPF 會顯示原文"),

        ("no value in the @ string table", "@ 的字串表裡沒有值"),

        ("no .resx file in this family for expected culture @",
         "這一族的 .resx 裡沒有預期語言 @ 的那一份"),

        ("written in the XAML, so every language shows this text; move it to a resource if it should be translated",
         "寫在 XAML 裡，所以每一個語言都會顯示這段字；它該被翻譯的話，把它搬進資源檔"),

        ("the translation uses @ but the source only has @, so String.Format throws FormatException when the code passes the source's arguments",
         "翻譯用了 @ 而原文只有 @，所以程式照原文的參數呼叫 String.Format 時會丟 FormatException"),

    ];

    /// <summary>
    /// 報告裡工具自己的句子（整行要對得上，`whole: true`）。
    /// ⚠ 條件式組出來的那幾行**每一種變體都要列**（`measurements`、`resolution`、判定計數那行）：
    /// 只列一種就是一半的專案看到半中半英，而那件事眼睛看不出來（由 `ChineseTests` 擋）。
    /// ⚠ 欄位對齊的空白自己算：中文是全形，照抄英文的空白數會歪。
    /// </summary>
    private static readonly (string En, string Zh)[] Lines =
    [
        // ---- check 的摘要
        ("xamlfit check — @ XAML file(s), @ measurable text site(s)",
         "xamlfit check —— @ 個 XAML 檔、@ 個量得到的文字位置"),
        ("  mode             pseudo (simulated expansion — reports risk, never fails the build)",
         "  模式           pseudo（模擬膨脹 —— 只報風險，永遠不擋版）"),
        ("  cultures         @", "  語言           @"),
        ("(none — only the source language was checked)", "（沒有 —— 只檢查了原文那一個語言）"),
        ("  avalonia font    @  (declared in the config; widths rounded up to whole pixels)",
         "  Avalonia 字型  @（設定檔宣告的；寬度無條件進位到整數像素）"),
        ("  winui font       @ @  (WinUI 3's default theme; widths rounded up to whole pixels)",
         "  WinUI 字型     @ @（WinUI 3 預設主題的；寬度無條件進位到整數像素）"),
        ("  uwp font         @ @  (UWP's system styles and WinUI 2; widths rounded up to whole pixels)",
         "  UWP 字型       @ @（UWP 的系統樣式與 WinUI 2；寬度無條件進位到整數像素）"),
        ("  default font     @  (used where XAML sets no FontFamily; WPF takes it from the Windows display language)",
         "  預設字型       @（XAML 沒設 FontFamily 的地方用它；WPF 是照 Windows 的顯示語言挑的）"),
        ("  measurements     @  (@ translated, @ source-language)",
         "  量測           @（@ 筆翻譯、@ 筆原文）"),
        ("  measurements     @", "  量測           @"),
        ("  !! @ measurement(s) were NOT judged because the width cannot be trusted:",
         "  !! 有 @ 筆量測**沒有**判定，因為寬度不能信："),
        ("  not judged       @  (format placeholders like {0}: the displayed length depends on run-time values)",
         "  沒有判定       @（像 {0} 這種格式佔位字：顯示出來多長要看執行期的值）"),
        ("  !! @ resource string(s) have no source text to expand (pass --resx pointing at the neutral-culture .resx)",
         "  !! 有 @ 個資源字串沒有原文可以膨脹（--resx 指到中性語言那份 .resx）"),
        ("  missing strings  @  (key has no value in that culture)",
         "  缺的字串       @（這個鍵在那個語言裡沒有值）"),
        ("  suppressed       @", "  壓掉的         @"),
        ("  in baseline      @", "  在 baseline 裡 @"),
        ("  resolution       @%  (@ measured, @ blocked; @ with no width bound, @ in templates and @ window titles drawn by Windows are not checked)",
         "  可解析率       @%（量到 @ 個、卡住 @ 個；另外 @ 個沒有寬度上界、@ 個在樣板裡、@ 個是 Windows 自己畫的視窗標題，這些不檢查）"),
        ("  resolution       @%  (@ measured, @ blocked; @ with no width bound, @ in templates are not checked)",
         "  可解析率       @%（量到 @ 個、卡住 @ 個；另外 @ 個沒有寬度上界、@ 個在樣板裡，這些不檢查）"),
        ("       needs @ px, has @ px — over by @ px", "       要 @ px，只有 @ px —— 超出 @ px"),
        ("       needs @ px, has @ px", "       要 @ px，只有 @ px"),
        ("  … and @ more", "  …… 另外還有 @ 筆"),
        ("@ finding(s) at or above '@'", "有 @ 筆達到或超過 '@'"),

        // ---- check 的不可信理由（exit 3）
        ("no localizable text sites found — result is not trustworthy",
         "找不到任何可在地化的文字位置 —— 結果不能信"),
        ("resolution @% is below --min-coverage @% — result is not trustworthy",
         "可解析率 @% 低於 --min-coverage 的 @% —— 結果不能信"),
        ("nothing was measured — result is not trustworthy", "什麼都沒量到 —— 結果不能信"),
        ("baseline not written: the result is not trustworthy (see above) — fix that first",
         "沒有寫 baseline：結果不能信（見上面）—— 先處理那個"),
        ("--fail-on has no effect with --pseudo: it reports risk, never fails the build",
         "--fail-on 對 --pseudo 沒有作用：它報的是風險，永遠不擋 build"),
        ("@ of @ XAML file(s) could not be parsed (minimum @% must parse) — text inside them was not measured — result is not trustworthy",
         "有 @ 個 XAML 檔剖析失敗（共 @ 個，至少要有 @% 讀得進來）—— 裡面的字沒有量到 —— 結果不能信"),
        ("nothing was measured — --pseudo needs source strings: either literal text in the XAML, or --resx pointing at the neutral-culture .resx the keys come from",
         "什麼都沒量到 —— --pseudo 需要原文字串：XAML 裡寫死的字，或者 --resx 指到那些鍵所在的中性語言 .resx"),
        ("no translated string was actually measured — check --resx and that the keys match the ones the XAML refers to",
         "沒有任何一個翻譯過的字串真的被量到 —— 檢查 --resx，以及那些鍵跟 XAML 引用的對不對得上"),
        ("not one string could be measured reliably for: @ — result is not trustworthy for those cultures (export a font that covers the script, or leave them out with --culture)",
         "這些語言沒有任何一個字串量得可靠：@ —— 那幾個語言的結果不能信（匯出一支涵蓋那套文字的字型，或者用 --culture 把它們排除）"),

        // ---- budget 的摘要
        ("xamlfit budget — @ XAML file(s), @ localizable text site(s)",
         "xamlfit budget —— @ 個 XAML 檔、@ 個可在地化的文字位置"),
        ("  strings            @", "  字串             @"),
        ("    measured         @  (a pixel budget was computed)", "    量到的         @（算出了像素預算）"),
        ("    wraps            @  (text wraps freely: no horizontal limit)",
         "    會換行的       @（字可以自由換行：沒有水平上界）"),
        ("    no-declared-limit @  (no width bound found — NOT a guarantee it cannot clip)",
         "    沒宣告上界的   @（找不到寬度上界 —— 這**不**保證它不會被裁掉）"),
        ("    not-analysed     @  (a bound exists but could not be resolved)",
         "    沒分析的       @（有上界，但解不出來）"),
        ("  sites              @ localizable, @ symbol-only (skipped)",
         "  位置             @ 個可在地化、@ 個只有符號（跳過）"),
        ("    measured         @", "    量到的         @"),
        ("    blocked          @  (a bound exists but could not be resolved)",
         "    卡住的         @（有上界，但解不出來）"),
        ("    no width bound   @", "    沒有寬度上界   @"),
        ("    in a template    @  (width is decided where the template is used)",
         "    在樣板裡的     @（寬度是在用到樣板的地方決定的）"),
        ("    drawn by Windows @  (window titles: the title bar is not modeled)",
         "    Windows 畫的   @（視窗標題：標題列沒有建模）"),
        ("  resolution         @%  (measured ÷ (measured + blocked))",
         "  可解析率         @%（量到的 ÷（量到的 + 卡住的））"),
        ("  coverage           @%  (of all localizable sites, informational)",
         "  覆蓋率           @%（占所有可在地化位置，純參考）"),
        ("  suppressed         @", "  壓掉的           @"),
        ("tightest slots (headroom before translation):", "最擠的那幾格（翻譯前還剩多少）："),
        ("   ← does not fit even now, before translation", "   ← 還沒翻譯就已經放不下"),
        ("   ← will not fit when translated", "   ← 翻譯之後會放不下"),

        // ---- resources
        ("xamlfit resources — @ translated .resx table(s) compared",
         "xamlfit resources —— 比對了 @ 份翻譯過的 .resx 字串表"),

        // ---- screen
        ("xamlfit screen — @ theme(s) recorded (@)", "xamlfit screen —— 紀錄裡有 @ 個主題（@）"),
        ("measured text: @ decided, @ not measured", "量到的文字：判定了 @ 筆、@ 筆沒量到"),
        ("     @ line(s) @ tall, only @ visible (beyond by @)", "     @ 行、排出來 @ 高，看得到的只有 @（超出 @）"),
        ("  clipped but allowed by the scenario list: @", "    被裁掉但情境清單允許的：@"),
        ("  not measured:", "    沒量到的："),
        ("decided: @% of the recorded text slots (@ of @)",
         "判定了：紀錄裡的文字格有 @%（@／@）"),
        ("left out: @ control(s) with no text (colour swatches, sliders, image-only)",
         "不算進去：@ 個控制項沒有字（色塊、滑桿、只有圖的）"),
        ("note: --fail-on has no effect here — every finding of this entry is an observed fact",
         "note: --fail-on 在這個入口沒有作用 —— 這個入口的每一筆都是量到的事實"),
        ("     exporter says @, this tool measures @ (differs by @, tolerance @)",
         "       匯出端說 @，這支工具量到 @（差 @，容差 @）"),
        ("  needs @ has @ (over by @)", "  要 @ 只有 @（超出 @）"),
        ("  multi-line", "  多行"),
        ("result not trustworthy: the screen data does not match the expected fingerprint @",
         "結果不能信：畫面資料跟預期的指紋對不上 @"),
        ("result not trustworthy: @ is missing @ control(s) that the scenario list requires: @",
         "結果不能信：@ 少了 @ 個情境清單要求的控制項：@"),
        ("scenario: @  (the list names no required controls, so nothing here checks for a short recording)",
         "情境：@（清單沒有點名任何必要控制項，所以這裡沒有東西在擋「紀錄少交控制項」）"),
        ("scenario: @  (@ required control(s) present in every recording)",
         "情境：@（@ 個必要控制項，每一份紀錄都有）"),
        ("  @ line(s), but the scenario list says this control is single-line",
         "  排成 @ 行，但情境清單說這個控制項是單行"),
        ("result not trustworthy: @ control(s) where this tool's own measurement disagrees with the exporter's",
         "結果不能信：有 @ 個控制項，這支工具自己量的跟匯出端的對不上"),
        ("result not trustworthy: nothing was decided — no control carried a text measurement that the scenario list declares a policy for",
         "結果不能信：什麼都沒判定 —— 沒有任何控制項帶著「情境清單有宣告政策」的文字量測"),
        ("result not trustworthy: @", "結果不能信：@"),

        // ---- 2026-12-10 漏翻測試抓到的四處（表是從實際輸出建的，這些句子只在某個計數器非零時才印）
        ("       characters with no metrics: ", "       度量檔裡沒有的字："),
        ("  (export the font WPF falls back to for them: @)",
         "  （匯出 WPF 拿來補這些字的字型：@）"),
        ("only @% of the @ XAML file(s) is WPF — result is not trustworthy",
         "XAML 檔裡只有 @% 是 WPF（共 @ 個）—— 結果不能信"),
        ("no metrics file found (looked for xamlfit.fonts.json.gz and xamlfit.fonts.json); run 'xamlfit fonts export' first",
         "找不到度量檔（找過 xamlfit.fonts.json.gz 與 xamlfit.fonts.json）；先跑 'xamlfit fonts export'"),
        ("only: @ (the whole project is still scanned for styles, fonts and strings; summary.files counts what was scanned)",
         "only: @（整個專案照樣掃過：樣式、字型與字串在別的檔裡；summary.files 算的是掃過的檔）"),
        ("    @ @  (@ new, @ already in the baseline)", "    @ @（@ 筆新的、@ 筆已經在 baseline 裡）"),
        ("@: NOT checked. Text without an explicit FontFamily is drawn with '@' on that language's Windows, " +
         "and the metrics file has no such font. Export it (xamlfit fonts export --family \u0022@\u0022 --merge), " +
         "leave the culture out with --culture, or map it to another font under \u0022defaultFontByCulture\u0022 in xamlfit.config.json.",
         "@：沒有檢查。沒寫 FontFamily 的字，在那個語言的 Windows 上是用 '@' 畫的，而度量檔裡沒有這支字型。" +
         "把它匯出來（xamlfit fonts export --family \u0022@\u0022 --merge）、用 --culture 把那個語言排除掉，" +
         "或者在 xamlfit.config.json 的 \u0022defaultFontByCulture\u0022 裡把它對應到另一支字型。"),
        (" (@ faces, generated @)", "（@ 個字面，@ 產生的）"),

        // ---- 共用的盲區說明（Pipeline）
        ("  !! @ file(s) failed to parse and were not analysed:", "  !! 有 @ 個檔剖析失敗，沒有分析："),
        ("  !! @ string table(s) (.resx/.resw) failed to parse and were not read:",
         "  !! 有 @ 份字串表（.resx／.resw）剖析失敗，沒有讀進來："),
        ("@ string table(s) (.resx/.resw) could not be parsed, so the strings in them were not checked — result is not trustworthy",
         "有 @ 份字串表（.resx／.resw）剖析失敗，裡面的字串沒有檢查 —— 結果不能信"),
        ("       … and @ more", "       …… 另外還有 @ 個"),
        ("  layout rounding  @ file(s) set UseLayoutRounding: WPF rounds every size to whole device pixels, and text sized to its content can lose about one pixel at its right edge. XamlFit measures without rounding.",
         "  版面取整       有 @ 個檔設了 UseLayoutRounding：WPF 會把每個尺寸取整到整個裝置像素，而寬度跟著內容長的文字右緣可能少掉大約一個像素。XamlFit 量的時候不取整。"),
        ("  !! @ file(s) are not WPF XAML (@) and were NOT analysed. XamlFit's chrome table, default font and layout rules are WPF's.",
         "  !! 有 @ 個檔不是 WPF XAML（@），**沒有**分析。XamlFit 的外框表、預設字型與版面規則都是 WPF 的。"),
        ("     Avalonia files are analysed once you name the font the App draws text with: set avalonia.defaultFontFamily in xamlfit.config.json (for example Inter).",
         "     在 xamlfit.config.json 設定 avalonia.defaultFontFamily（App 拿來畫字的字型，例如 Inter），就會分析 Avalonia 的檔。"),
        ("     WinUI files are analysed when their project file references Microsoft.WindowsAppSDK or sets UseWinUI (WinUI 3), or makes them UWP with the system styles or WinUI 2.7 or 2.8. Other WinUI 2 versions, Uno and files with no project file above them are not: their default styles were never measured.",
         "     專案檔引用 Microsoft.WindowsAppSDK 或設了 UseWinUI（WinUI 3），或是 UWP 而且用系統樣式、WinUI 2.7、2.8 的 WinUI 檔會分析。別的 WinUI 2 版本、Uno、往上找不到專案檔的不分析：它們的預設樣式沒量過。"),
        ("  external theme '@' (merged in @): using the chrome, fonts and casing measured for @.",
         "  外部主題 '@'（在 @ 裡被合併進來）：用的是替 @ 量過的外框、字型與大小寫規則。"),
        ("every scanned file", "每一個掃到的檔"),
        ("files under @", "@ 底下的檔"),
        ("  !! external theme '@' (merged in @) restyles standard controls in @@.",
         "  !! 外部主題 '@'（在 @ 裡被合併進來）把 @ 裡的標準控制項重新設計了樣式@。"),
        ("  !! no font metrics for: @  (run 'xamlfit fonts export --family @', or list the family under @ if target machines do not have it)",
         "  !! 這些字型沒有度量：@（跑 'xamlfit fonts export --family @'，或者目標機器沒有它的話，把那個家族列在 @ 底下）"),
        ("  !! @ xamlfit-ignore comment(s) have no reason, or a commented-out element or text after them, and were NOT applied",
         "  !! 有 @ 條 xamlfit-ignore 註解沒有寫理由，或者後面接的是註解掉的元素或文字，**沒有**生效"),
        ("why sites are blocked:", "位置卡住的原因："),
        ("  (other reasons — see --json)", "  （其他原因 —— 看 --json）"),

        ("     Their chrome is defined outside this project, so text inside them is reported as blocked.\n" +
         "     Declare the real chrome under \u0022chrome\u0022 in xamlfit.config.json, or pass --assume-default-theme\n" +
         "     if the theme does not change control padding.",
         "     它們的內距定義在這個專案外面，所以裡面的字一律報成卡住。\n" +
         "     在 xamlfit.config.json 的 \u0022chrome\u0022 裡宣告真正的內距，或者加 --assume-default-theme\n" +
         "     （前提是那個佈景沒有改控制項的內距）。"),
        ("controls whose chrome is not known (declare under \u0022chrome\u0022 in xamlfit.config.json to unblock):",
         "內距不明的控制項（在 xamlfit.config.json 的 \u0022chrome\u0022 裡宣告就解得開）："),

        // ---- Markdown
        ("## XamlFit — text-fit check", "## XamlFit —— 文字放得下嗎"),
        ("✅ **PASS**", "✅ **通過**"),
        ("❌ **FAIL**", "❌ **沒通過**"),
        ("@ · **@ fail**, @ warn, @ info · @ measurement(s) of @ site(s) in @ XAML file(s) · resolution @%",
         "@ · **@ 筆 fail**、@ 筆 warn、@ 筆 info · @ 筆量測、@ 個位置、@ 個 XAML 檔 · 可解析率 @%"),
        ("⚠️ **NOT TRUSTWORTHY** (exit 3)", "⚠️ **結果不能信**（exit 3）"),
        ("Cultures: @.", "語言：@。"),
        ("none (source language only)", "沒有（只有原文那個語言）"),
        ("Mode: `--pseudo` (simulated expansion — reports risk, never fails the build).",
         "模式：`--pseudo`（模擬膨脹 —— 只報風險，永遠不擋版）。"),
        ("> ⚠️ **The result can't be trusted.** Too little was measured to call this a pass; see the console output of the run for the reason.",
         "> ⚠️ **結果不能信。** 量到的太少，不足以說它過了；原因看那一次執行的主控台輸出。"),
        ("> ⚠️ **Not checked:** @ — text without a FontFamily is drawn with @ on that language's Windows, and the metrics file has no such font.",
         "> ⚠️ **沒有檢查：** @ —— 沒設 FontFamily 的字，在那個語言的 Windows 上是用 @ 畫的，而度量檔裡沒有這支字型。"),
        ("> ⚠️ **Parse failed:** @ — this file is missing from the check above.",
         "> ⚠️ **剖析失敗：** @ —— 上面那份檢查沒有包含這個檔。"),
        ("> ⚠️ **@ measurement(s) not judged** because the width can't be trusted:",
         "> ⚠️ **有 @ 筆量測沒有判定**，因為寬度不能信："),
        ("<sub>… and @ more — see the JSON report artifact.</sub>",
         "<sub>…… 另外還有 @ 筆 —— 看 JSON 報告那個 artifact。</sub>"),
        ("<details><summary>@ info finding(s) (do not fail the build)</summary>",
         "<details><summary>@ 筆 info（不會擋版）</summary>"),
        ("@ in the baseline", "@ 筆在 baseline 裡"),
        ("@ site(s) blocked (width not readable)", "@ 個位置卡住（寬度讀不到）"),
        ("@ with no width bound", "@ 個沒有寬度上界"),
        ("@ in templates", "@ 個在樣板裡"),
        ("@ window title(s) drawn by Windows", "@ 個視窗標題是 Windows 自己畫的"),
        ("@ with run-time placeholders like {0}", "@ 個帶著像 {0} 這種執行期才知道的佔位字"),
        ("@ suppressed via xamlfit-ignore", "@ 個被 xamlfit-ignore 壓掉"),
        ("**Not checked for width:** @", "**寬度沒有檢查的：** @"),
        ("<sub>Generated by XamlFit · static text-fit check for WPF XAML</sub>",
         "<sub>由 XamlFit 產生 · WPF XAML 的靜態文字放得下嗎檢查</sub>"),
        ("| Location | Kind | Culture | Key | Text | Detail |", "| 位置 | 類別 | 語言 | 鍵 | 字 | 說明 |"),
        ("needs @ px, has @ px", "要 @ px，只有 @ px"),
    ];

    private static readonly Lazy<(Regex Re, string Zh)[]> Whole = new(() => Build(Lines, whole: true));
    private static readonly Lazy<(Regex Re, string Zh)[]> Fragments = new(() => Build(Pieces, whole: false));

    /// <summary>
    /// 片段之間的分隔符號。⚠ **它自己不算「翻到了」** —— 不然一句英文只因為分號換成全形
    /// 就會被當成翻好了，交出去的是一句英文配一個中文標點。
    /// </summary>
    private static readonly Lazy<Regex> Joiner =
        new(() => new Regex(Regex.Escape("; "), RegexOptions.CultureInvariant, Timeout));

    /// <summary>報告裡工具自己的一整行。翻不到就照英文印。</summary>
    public static string Note(string n) => TryNote(n, out var zh) ? zh : n;

    public static bool TryNote(string n, out string zh)
    {
        zh = n;
        if (n.Length > Longest) return false;
        try
        {
            foreach (var (re, text) in Whole.Value)
                if (re.Match(n) is { Success: true } m)
                {
                    zh = m.Result(text);
                    return true;
                }
        }
        // ⚠ 2026-12-25 稽核 F35：洞吃的是掃描來的字（字型名、檔名），重複某一句的分隔符號就能讓一條多洞的樣式
        //   回溯到逾時 —— 以前這個例外一路飛到 Program，整支工具當掉。翻不到就照英文印（類別說明那一句）；
        //   第一條逾時就停，不再試剩下的樣式（每一條都可能再吃一秒）。
        catch (RegexMatchTimeoutException) { zh = n; }
        return false;
    }

    /// <summary>
    /// 一筆 finding 的 `Warning`。片段照順序一段一段換 —— **一段都沒換到就算翻不到**，
    /// 照英文印（不要交出一句半中半英的話）。
    /// </summary>
    public static string Message(string m) => TryMessage(m, out var zh) ? zh : m;

    public static bool TryMessage(string m, out string zh)
    {
        zh = m;
        if (m.Length == 0 || m.Length > Longest) return false;
        var text = m;
        var hit = false;
        try
        {
            foreach (var (re, piece) in Fragments.Value)
                if (re.IsMatch(text))
                {
                    text = re.Replace(text, piece);
                    hit = true;
                }
            if (!hit) return false;
            text = Joiner.Value.Replace(text, "；");
        }
        catch (RegexMatchTimeoutException) { return false; }   // 同 TryNote：照英文印，不要當掉（2026-12-25 稽核 F35）
        zh = text;
        return true;
    }

    private static (Regex Re, string Zh)[] Build((string En, string Zh)[] table, bool whole)
    {
        var made = new (Regex, string)[table.Length];
        for (var i = 0; i < table.Length; i++)
        {
            var (en, zh) = table[i];
            var holes = en.Count(c => c == Hole);
            if (holes != zh.Count(c => c == Hole))
                throw new InvalidOperationException(
                    $"the English and Chinese text do not have the same number of '{Hole}' holes: {en}");

            var pattern = string.Join("(.+?)", en.Split(Hole).Select(Regex.Escape));
            // ⚠ 用 \A…\z 而不是 ^…$：`$` 在結尾的換行之前也成立，而 Markdown 那些句子本身帶 \n。
            var options = RegexOptions.CultureInvariant;
            if (whole)
            {
                pattern = @"\A" + pattern + @"\z";
                options |= RegexOptions.Singleline;
            }
            // ⚠ **不要加 `RegexOptions.NonBacktracking`。** 它在這種樣式下（跳脫過的字面值 + `(.+?)`）
            //   會回報 `Success == true` 而**擷取群組是空的** —— 2026-12-10 在 XamlKeys 實測，
            //   貪婪、惰性、有無 Singleline 都一樣。那個失敗不丟例外，只讓每個數字從中文句子裡消失。
            //   ⚠ XamlA11y 的 Zh.cs 用它是**對的**（具名群組，實測擷取得到），不要照抄它那一行過來。
            made[i] = (new Regex(pattern, options, Timeout),
                       string.Join("", zh.Split(Hole).Select((p, k) => k == 0 ? p : "${" + k + "}" + p)));
        }
        return made;
    }

    private const char Hole = '@';

    /// <summary>比對的長度上限。掃描來的字可以很長，而翻譯失敗絕不能變成當掉。</summary>
    private const int Longest = 8000;

    /// <summary>比對一條樣式的上限。</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
}
