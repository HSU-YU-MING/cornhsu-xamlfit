namespace XamlFit.Core.Analysis;

/// <summary>一條規則的對外說明。<c>Short</c> 是一行，<c>Full</c> 是 SARIF 的 fullDescription。</summary>
public sealed record RuleDoc(FitKind Kind, string Short, string Full);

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
            "The translated string is wider than its slot, the text does not wrap and no trimming is set, so it spills out or is cut off. This case does not raise IsTextTrimmedChanged at runtime, so only static measurement finds it."),
        new(FitKind.Trimmed, "Text is shortened with an ellipsis",
            "The translated string is wider than its slot. Trimming is set, so it renders as an ellipsis rather than spilling out, but information is lost."),
        new(FitKind.VerticalClip, "Wrapped text does not fit the fixed height",
            "The string wraps to more lines than the declared height can show, so the tail is cut off."),
        new(FitKind.Reflow, "Wrapped text takes more lines than the source language",
            "The string wraps to more lines than the source language does, and the height is automatic, so the layout grows downward instead of clipping. Nothing is lost; the screen moves."),
        new(FitKind.Tight, "Text nearly fills its slot",
            "The string fits but leaves less slack than the configured safety margin, so a small change to the text or the font will break it."),
        new(FitKind.MissingTranslation, "String has no translation in this language",
            "The source-language string table has this key and this language's does not, so WPF shows the source text."),
        new(FitKind.PlaceholderMismatch, "Translation does not match the source's format items",
            "The source string is a composite format string ({0}, {1}…). The translation uses an index the source does not have or has an unescaped brace, so String.Format throws FormatException (error); or it drops an index, so that value is not shown in this language (warning)."),
        new(FitKind.HardCodedText, "Text written into the XAML of a translated project",
            "The project has string tables, and this text is not in them: every language shows the same words. Not a width problem, and not always wrong (a product name), which is why it is info."),
        new(FitKind.MissingResourceFile, "A resource family is missing a whole expected language file",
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

    public static void Print(TextWriter o, double tightMargin)
    {
        o.WriteLine("xamlfit measures what each string will actually be as wide as, in every language the");
        o.WriteLine("project ships, and reports the ones that will not fit the slot the XAML gives them.");
        o.WriteLine("It never starts your app: https://github.com/HSU-YU-MING/cornhsu-xamlfit");
        o.WriteLine();

        o.WriteLine("── width, measured ──");
        foreach (var r in Catalogue.Where(r => IsMeasured(r.Kind))) One(r);
        o.WriteLine();

        o.WriteLine("── translation completeness (no pixels involved) ──");
        foreach (var r in Catalogue.Where(r => !IsMeasured(r.Kind))) One(r);
        o.WriteLine();

        o.WriteLine("── what the severities mean ──");
        o.WriteLine("  fail  information is lost or the app throws: this is what the gate stops");
        o.WriteLine("  warn  the screen is wrong or fragile, but nothing is lost outright");
        o.WriteLine("  info  counted and reported, never gated");
        o.WriteLine($"  The safety margin behind 'tight' is {tightMargin:0.#}% of the slot (marginPercent in the config, or --margin).");
        o.WriteLine();

        o.WriteLine("── not in code scanning ──");
        o.WriteLine("  SARIF carries only the kinds above that are not marked [json only], so the GitHub");
        o.WriteLine("  Security tab never shows those. They are still in --json, --md and the console:");
        o.WriteLine("  an empty Security tab is not a clean project.");
        o.WriteLine();

        o.WriteLine("── frameworks ──");
        o.WriteLine("  reads                       WPF");
        o.WriteLine("  found, named, not analysed  WinUI/UWP, Avalonia, .NET MAUI, Xamarin.Forms");
        o.WriteLine("  Both .xaml and .axaml are scanned. Avalonia's own extension is .axaml, and a tool");
        o.WriteLine("  that does not even look at it reports '0 XAML files' — which reads exactly like");
        o.WriteLine("  'you pointed me at the wrong folder'. Found and named is the honest answer.");
        o.WriteLine();
        o.WriteLine("  The chrome table, the default font and every layout rule here were measured");
        o.WriteLine("  against real WPF windows. Claiming a framework without measuring it is worse");
        o.WriteLine("  than not supporting it, so those files are named rather than guessed at.");
        o.WriteLine();
        o.WriteLine("  .NET MAUI will not be added, and that is a decision, not a backlog item:");
        o.WriteLine("  the same XAML measures differently per platform (LineHeight applies only to");
        o.WriteLine("  wrapped text on Android, to single lines on Windows; FontSize can be OnPlatform;");
        o.WriteLine("  FontAutoScalingEnabled lets the user's system text size change it at run time).");
        o.WriteLine("  'Does this text fit' has no single answer there, so there is no honest one to give.");
        o.WriteLine();
        o.WriteLine("── exit codes ──");
        o.WriteLine("  0 pass   1 findings at or above --fail-on   2 usage, config or input error");
        o.WriteLine("  3 result not trustworthy (nothing could be measured, or coverage below the floor)");
        o.WriteLine();
        o.WriteLine("Exit 3 is the one worth reading twice: it means this run proves nothing, which is");
        o.WriteLine("different from passing. Missing font metrics are the usual cause.");

        void One(RuleDoc r)
        {
            var tags = InSarif(r.Kind) ? "" : "  [json only]";
            o.WriteLine($"  {FitFinding.KindSlug(r.Kind),-22} {FitFinding.SeveritySlug(DefaultSeverity(r.Kind))}{tags}");
            o.WriteLine($"      {r.Short}");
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
