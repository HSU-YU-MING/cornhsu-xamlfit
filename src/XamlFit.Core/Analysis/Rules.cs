namespace XamlFit.Core.Analysis;

/// <summary>
/// 一條規則的對外說明。<c>Short</c> 是一行，<c>Full</c> 是 SARIF 的 fullDescription。
///
/// ⚠ <c>ShortZh</c> 是 <c>Short</c> 的繁體中文，寫在它旁邊 —— 加一條規則時中文的位置就在眼前。
/// ⚠ <b><c>Full</c> 刻意只有英文</b>：它唯一的出口是 SARIF，而 SARIF 是給程式讀的
///   （進 GitHub 的 Security tab），不隨 <c>--lang</c> 變。要翻它就得先決定 SARIF 要不要
///   隨語言分叉，那是另一件事，而且答案是不要。
/// </summary>
public sealed record RuleDoc(FitKind Kind, string Short, string ShortZh, string Full)
{
    /// <summary>一行說明，照語言挑。</summary>
    public string ShortIn(Report.Lang lang) => lang.T(Short, ShortZh);
}

/// <summary>
/// <c>--rules</c>（0.14）印的規則目錄，**同時也是 SARIF 的規則清單**。
/// 四件套對齊：四支都要能一行問出「你到底在檢查什麼」。
///
/// ⚠ 這張表以前住在 <c>CheckReport.ToSarif</c> 裡。搬出來是因為兩邊各留一份的話，
///   改了一邊另一邊會靜靜地變成舊文案 —— 而 SARIF 進 GitHub 的 Security tab，
///   沒有人會把它跟 CLI 的輸出並排比對。<c>RulesTests</c> 釘著「兩邊同一份」。
///
/// ⚠ SARIF 只輸出 <see cref="SarifKinds"/> 那六種，<c>--rules</c> 印全部九種。
///   差別不是漏了 —— reflow 與 hard-coded-text 是 info（不是缺陷，灌進 Security tab 是噪音），
///   missing-resource-file 是整份語言檔不見（那是專案設定，不是某一行的缺陷）。
///   但目錄一定要講它們，而且要講「為什麼 code scanning 看不到」：
///   使用者在 Security tab 上看不到就當成沒這回事，正是「沒分析」被讀成「沒問題」。
/// </summary>
public static class Rules
{
    /// <summary>九種判定的完整目錄，順序照 <see cref="FitKind"/>。</summary>
    public static readonly RuleDoc[] Catalogue =
    [
        new(FitKind.Overflow, "Text does not fit and is clipped",
            "文字放不下，被切掉了",
            "The translated string is wider than its slot, the text does not wrap and no trimming is set, so it spills out or is cut off. This case does not raise IsTextTrimmedChanged at runtime, so only static measurement finds it."),
        new(FitKind.Trimmed, "Text is shortened with an ellipsis",
            "文字被省略號截短了",
            "The translated string is wider than its slot. Trimming is set, so it renders as an ellipsis rather than spilling out, but information is lost."),
        new(FitKind.VerticalClip, "Wrapped text does not fit the fixed height",
            "換行之後的文字放不進寫死的高度",
            "The string wraps to more lines than the declared height can show. WPF lays every line out anyway: " +
            "measured on a real window, a TextBlock with Height=\"40\" whose text wraps to 8 lines still reports " +
            "ActualHeight 121.92 and draws every glyph, so the tail spills out of the box rather than being trimmed " +
            "— and whether anyone sees it depends on whether an ancestor clips. Only with TextTrimming on does WPF " +
            "really cut it (then it lays out 2 lines and trims). Either way the text does not fit the height you declared."),
        new(FitKind.Reflow, "Wrapped text takes more lines than the source language",
            "換行之後的行數比原文語言多",
            "The string wraps to more lines than the source language does, and the height is automatic, so the layout grows downward instead of clipping. Nothing is lost; the screen moves."),
        new(FitKind.Tight, "Text nearly fills its slot",
            "文字幾乎把它的位子填滿了",
            "The string fits but leaves less slack than the configured safety margin, so a small change to the text or the font will break it."),
        new(FitKind.MissingTranslation, "String has no translation in this language",
            "這個語言沒有這一句的翻譯",
            "The source-language string table has this key and this language's does not, so WPF shows the source text."),
        new(FitKind.PlaceholderMismatch, "Translation does not match the source's format items",
            "翻譯裡的格式項目跟原文對不上",
            "The source string is a composite format string ({0}, {1}…). The translation uses an index the source does not have or has an unescaped brace, so String.Format throws FormatException (error); or it drops an index, so that value is not shown in this language (warning)."),
        new(FitKind.HardCodedText, "Text written into the XAML of a translated project",
            "有在做翻譯的專案，卻把這段文字寫死在 XAML 裡",
            "The project has string tables, and this text is not in them: every language shows the same words. Not a width problem, and not always wrong (a product name), which is why it is info."),
        new(FitKind.MissingResourceFile, "A resource family is missing a whole expected language file",
            "同一組資源檔少了整個語言的那一份",
            "One language of this string table has no file at all, so every string in it falls back to the source language. A project setting, not a defect on one line."),
    ];

    /// <summary>SARIF 的規則清單。⚠ 不要改成 <see cref="Catalogue"/> 全部：見類別註解。</summary>
    public static (FitKind, string, string)[] SarifKinds =>
        [.. Catalogue.Where(r => InSarif(r.Kind)).Select(r => (r.Kind, r.Short, r.Full))];

    /// <summary>
    /// 這一種會不會進 SARIF。info 的兩種與整份檔案不見的那種不進去（理由見類別註解）。
    /// ⚠ 這個判斷跟 <c>ToSarif</c> 過濾 results 的那一行必須一致，否則規則清單會列出
    ///   永遠不會有結果的規則，或者反過來出現沒有宣告過的 ruleId（SARIF 不合規）。
    /// </summary>
    public static bool InSarif(FitKind k) => k is not (FitKind.Reflow or FitKind.HardCodedText or FitKind.MissingResourceFile);

    /// <summary>這一種實際量不量寬度。翻譯完整度那四種沒有像素值，報告裡那幾欄是空的。</summary>
    public static bool IsMeasured(FitKind k) => k is
        FitKind.Overflow or FitKind.Trimmed or FitKind.VerticalClip or FitKind.Reflow or FitKind.Tight;

    /// <summary>
    /// ⚠ 一段散文寫成**一個** <c>Lang.T</c>，裡面用 <c>\n</c> 自己斷行 —— 中文是雙寬字，
    /// 折點跟英文不一樣，一行一個 <c>T</c> 的話每一行都是半句話，翻出來會散掉
    /// （XamlContrast 的覆蓋率提示踩過同一件事）。
    /// ⚠ 用 <c>"\n"</c> 跳脫，**不要用 raw string literal**：CRLF 的工作區會讓它的內容
    /// 在本機與 CI 上不一樣（PolyMigrate 踩過）。
    /// ⚠ 對齊的那幾欄（slug、判定、<c>[json only]</c>、框架名、退出碼）**刻意不翻**：
    /// 那是識別字，而且翻了欄就歪了。
    /// </summary>
    public static void Print(TextWriter o, double tightMargin, Report.Lang lang)
    {
        void Para(string text, string indent = "  ")
        {
            foreach (var line in text.Split('\n')) o.WriteLine(line.Length == 0 ? "" : indent + line);
        }
        void Head(string title) { o.WriteLine(); o.WriteLine($"── {title} ──"); }

        Para(lang.T(
            "xamlfit measures what each string will actually be as wide as, in every language the\n"
            + "project ships, and reports the ones that will not fit the slot the XAML gives them.\n"
            + "It never starts your app: https://github.com/HSU-YU-MING/cornhsu-xamlfit",
            "xamlfit 量每一句話實際上會有多寬 —— 專案出貨的每一個語言都量 —— 然後報出放不進\n"
            + "XAML 給它的那個位子的那些。它不會啟動你的 App：\n"
            + "https://github.com/HSU-YU-MING/cornhsu-xamlfit"), indent: "");

        Head(lang.T("width, measured", "量得到寬度的"));
        foreach (var r in Catalogue.Where(r => IsMeasured(r.Kind))) One(r);

        Head(lang.T("translation completeness (no pixels involved)", "翻譯完整度（跟像素無關）"));
        foreach (var r in Catalogue.Where(r => !IsMeasured(r.Kind))) One(r);

        Head(lang.T("what the severities mean", "判定是什麼意思"));
        Para(lang.T(
            "fail  information is lost or the app throws: this is what the gate stops\n"
            + "warn  the screen is wrong or fragile, but nothing is lost outright\n"
            + "info  counted and reported, never gated\n"
            + $"The safety margin behind 'tight' is {tightMargin:0.#}% of the slot (marginPercent in the config, or --margin).",
            "fail  資訊掉了，或 App 會丟例外：這是 gate 會擋的那一種\n"
            + "warn  畫面是錯的、或很脆弱，但沒有東西整個不見\n"
            + "info  會數、會報，永遠不擋\n"
            + $"'tight' 背後那個安全邊界現在是位子的 {tightMargin:0.#}%（設定檔的 marginPercent，或 --margin）。"));

        Head(lang.T("not in code scanning", "code scanning 看不到的"));
        Para(lang.T(
            "SARIF carries only the kinds above that are not marked [json only], so the GitHub\n"
            + "Security tab never shows those. They are still in --json, --md and the console:\n"
            + "an empty Security tab is not a clean project.",
            "SARIF 只帶上面**沒有**標 [json only] 的那幾種，所以 GitHub 的 Security tab 從來不會\n"
            + "顯示被標的那些。它們照舊在 --json、--md 與主控台裡：\n"
            + "**Security tab 是空的，不代表專案是乾淨的。**"));

        Head(lang.T("frameworks", "框架"));
        // ⚠ 左欄補到 28 欄寬。中文是雙寬字，所以空白數不一樣：「讀取」4 欄、
        //   「找到、點名、不分析」18 欄 —— 兩種語言各自算過，不是同一個補法
        Para(lang.T(
            "reads                       WPF\n"
            + "reads                       WinUI 3 (default theme; the project file references Microsoft.WindowsAppSDK)\n"
            + "reads                       UWP (system styles, or WinUI 2.7 / 2.8 merged as XamlControlsResources in App.xaml)\n"
            + "reads when declared         Avalonia (FluentTheme, SimpleTheme, SemiTheme; set avalonia.defaultFontFamily in the config)\n"
            + "found, named, not analysed  UWP with other WinUI 2 versions or no App.xaml, other WinUI/UWP, Avalonia (not declared), .NET MAUI, Xamarin.Forms",
            "讀取                        WPF\n"
            + "讀取                        WinUI 3（預設主題；專案檔引用 Microsoft.WindowsAppSDK）\n"
            + "讀取                        UWP（系統樣式，或在 App.xaml 合併 XamlControlsResources 的 WinUI 2.7／2.8）\n"
            + "宣告之後讀取                Avalonia（FluentTheme、SimpleTheme、SemiTheme；在設定檔寫 avalonia.defaultFontFamily）\n"
            + "找到、點名、不分析          別的 WinUI 2 版本或沒有 App.xaml 的 UWP、其他 WinUI/UWP, Avalonia（沒宣告時）, .NET MAUI, Xamarin.Forms"));
        Para(lang.T(
            "Both .xaml and .axaml are scanned. Avalonia's own extension is .axaml, and a tool\n"
            + "that does not even look at it reports '0 XAML files' — which reads exactly like\n"
            + "'you pointed me at the wrong folder'. Found and named is the honest answer.",
            ".xaml 與 .axaml 都會掃。.axaml 是 Avalonia 自己的副檔名，而一支連看都不看它的\n"
            + "工具會回報「0 個 XAML 檔」—— 那句話跟「你把資料夾指錯了」長得一模一樣。\n"
            + "找到並且點名，才是誠實的答案。"));
        o.WriteLine();
        Para(lang.T(
            "The chrome table, the default font and every layout rule here were measured\n"
            + "against real WPF windows (Avalonia's against Avalonia's own renderer, FluentTheme,\n"
            + "SimpleTheme and SemiTheme only: other themes, and project styles that change fonts\n"
            + "or padding, are reported as blocked; WinUI 3's against a real WinUI 3 window, Windows App SDK 1.7 default\n"
            + "theme, the same way; UWP's against real Windows.UI.Xaml on Windows 11, one table per style set).\n"
            + "Claiming a framework without measuring it is worse than not\n"
            + "supporting it, so those files are named rather than guessed at.",
            "這裡的外框尺寸表、預設字型與每一條版面規則，都是對真的 WPF 視窗量出來的\n"
            + "（Avalonia 的是對 Avalonia 自己的排版量的，只量了 FluentTheme、SimpleTheme、SemiTheme：別的主題、\n"
            + "改了字型或內距的專案樣式，一律報成量不到；WinUI 3 的是對真的 WinUI 3 視窗量的，\n"
            + "Windows App SDK 1.7 的預設主題，同樣的規矩；UWP 的是在 Windows 11 上對真的 Windows.UI.Xaml 量的，一套樣式一張表）。\n"
            + "宣稱支援一個框架而沒有真的去量，比不支援糟 —— 所以那些檔是被點名，不是被猜。"));
        o.WriteLine();
        Para(lang.T(
            ".NET MAUI will not be added, and that is a decision, not a backlog item:\n"
            + "the same XAML measures differently per platform (LineHeight applies only to\n"
            + "wrapped text on Android, to single lines on Windows; FontSize can be OnPlatform;\n"
            + "FontAutoScalingEnabled lets the user's system text size change it at run time).\n"
            + "'Does this text fit' has no single answer there, so there is no honest one to give.",
            ".NET MAUI **不會**加進來，而那是一個決定，不是待辦事項：同一份 XAML 在各平台量\n"
            + "出來就是不一樣（LineHeight 在 Android 只影響換行的文字、在 Windows 連單行也算；\n"
            + "FontSize 可以寫成 OnPlatform；而 FontAutoScalingEnabled 讓使用者的系統字級在\n"
            + "**執行期**改變它）。「這段字放得下嗎」在那裡沒有單一答案，所以也沒有一個誠實的\n"
            + "答案可以給。"));

        Head(lang.T("exit codes", "退出碼"));
        Para(lang.T(
            "0 pass   1 findings at or above --fail-on   2 usage, config or input error\n"
            + "3 result not trustworthy: little of the XAML is WPF, too few XAML files or a\n"
            + "  string table could not be parsed, no localizable text, resolution below the\n"
            + "  floor, or nothing measured (--help lists every case, per command)",
            "0 通過   1 有達到 --fail-on 的發現   2 用法、設定或輸入檔錯誤\n"
            + "3 結果不能信：XAML 幾乎不是 WPF、讀得進來的 XAML 檔太少或有字串表讀不進來、\n"
            + "  一個可在地化的位置都沒有、可解析率低於下限，或什麼都量不到\n"
            + "  （--help 逐個指令列出全部情況）"));
        o.WriteLine();
        Para(lang.T(
            "Exit 3 is the one worth reading twice: it means this run proves nothing, which is\n"
            + "different from passing. Missing font metrics are the usual cause.",
            "exit 3 是值得讀兩次的那一個：它的意思是**這一跑什麼都證明不了**，而那跟通過是\n"
            + "兩件事。最常見的原因是缺字型度量。"), indent: "");

        void One(RuleDoc r)
        {
            var tags = InSarif(r.Kind) ? "" : "  [json only]";
            o.WriteLine($"  {FitFinding.KindSlug(r.Kind),-22} {FitFinding.SeveritySlug(DefaultSeverity(r.Kind))}{tags}");
            o.WriteLine($"      {r.ShortIn(lang)}");
        }
    }

    /// <summary>
    /// 預設判定。⚠ 這支工具沒有一張 <c>DefaultSeverity</c> 表 —— 判定在分析時逐筆決定
    /// （<c>placeholder-mismatch</c> 甚至同一種有 fail 與 warn 兩個結果，看是多了索引還是少了）。
    /// 所以這裡印的是「這一種通常是哪一級」，而 <c>RulesTests</c> 拿示範專案實跑一次，
    /// 確認印出來的跟真的發出來的對得上 —— 不然目錄會變成一份沒人驗的文件。
    /// </summary>
    public static FitSeverity DefaultSeverity(FitKind k) => k switch
    {
        FitKind.Overflow or FitKind.VerticalClip or FitKind.PlaceholderMismatch => FitSeverity.Fail,
        FitKind.Trimmed or FitKind.Tight or FitKind.MissingTranslation or FitKind.MissingResourceFile => FitSeverity.Warn,
        _ => FitSeverity.Info,
    };
}
