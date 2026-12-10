using XamlFit.Core.Analysis;

namespace XamlFit.Tests;

/// <summary>
/// <c>--rules</c>（0.14）：規則目錄。四件套對齊那一項。
///
/// 守四件事：
///   1. 目錄與 SARIF 的規則清單是**同一份**（這張表原本住在 <c>ToSarif</c> 裡）。
///      兩邊各留一份的話，改了一邊另一邊會靜靜地變成舊文案。
///   2. 九種判定一條都不能漏，而且印出來的判定要跟**分析器真的發出來的**一樣 ——
///      不然目錄會變成一份沒人驗的文件。
///   3. SARIF 看不到的那三種要標出來並講原因：使用者在 Security tab 上看不到就當成
///      沒這回事，正是「沒分析」被讀成「沒問題」。
///   4. 它不量東西，所以後面跟別的參數是用法錯誤。
/// </summary>
public class RulesTests
{
    private static string Catalogue()
    {
        var w = new StringWriter();
        Rules.Print(w, 5);
        return w.ToString();
    }

    [Fact] // ⚠ 新增一種判定而忘了寫說明，這條會紅。那正是它存在的理由
    public void Every_fit_kind_is_in_the_catalogue()
    {
        var text = Catalogue();
        foreach (FitKind k in Enum.GetValues<FitKind>())
        {
            Assert.Contains(FitFinding.KindSlug(k), text, StringComparison.Ordinal);
            var doc = Rules.Catalogue.SingleOrDefault(r => r.Kind == k);
            Assert.NotNull(doc);
            Assert.NotEqual("", doc.Short);
            Assert.NotEqual("", doc.Full);
        }

        Assert.Equal(Enum.GetValues<FitKind>().Length, Rules.Catalogue.Length);
    }

    [Fact] // ⚠ 重點：這張表原本住在 ToSarif 裡。搬出來之後 SARIF 必須讀同一份
    public void The_sarif_rule_list_comes_from_the_same_catalogue()
    {
        var sarifKinds = Rules.SarifKinds.Select(k => k.Item1).ToArray();
        Assert.Equal(Rules.Catalogue.Where(r => Rules.InSarif(r.Kind)).Select(r => r.Kind), sarifKinds);

        foreach (var (kind, shortText, fullText) in Rules.SarifKinds)
        {
            var doc = Rules.Catalogue.Single(r => r.Kind == kind);
            Assert.Equal(doc.Short, shortText);
            Assert.Equal(doc.Full, fullText);
        }
    }

    [Fact] // SARIF 宣告的規則與它實際輸出的結果必須是同一組：多宣告會列出永遠沒有結果的
           // 規則，少宣告會出現沒宣告過的 ruleId（SARIF 不合規）
    public void The_kinds_kept_out_of_sarif_are_exactly_the_ones_sarif_filters_out()
    {
        foreach (FitKind k in Enum.GetValues<FitKind>())
        {
            var filteredOut = k is FitKind.Reflow or FitKind.HardCodedText or FitKind.MissingResourceFile;
            Assert.Equal(!filteredOut, Rules.InSarif(k));
        }
    }

    [Fact] // 使用者在 Security tab 上看不到就當成沒這回事 —— 所以一定要講
    public void The_catalogue_marks_what_code_scanning_never_shows_and_says_so()
    {
        var text = Catalogue();
        Assert.Contains("[json only]", text, StringComparison.Ordinal);
        Assert.Contains("an empty Security tab is not a clean project", text, StringComparison.Ordinal);

        foreach (var r in Rules.Catalogue.Where(r => !Rules.InSarif(r.Kind)))
        {
            var line = text.Split('\n').Single(l => l.Contains(FitFinding.KindSlug(r.Kind), StringComparison.Ordinal)
                                                    && l.Contains("[json only]", StringComparison.Ordinal));
            Assert.NotNull(line);
        }
    }

    [Fact] // ⚠ 這支工具沒有一張 DefaultSeverity 表（判定在分析時逐筆決定），所以目錄印的
           // 判定必須拿原始碼比對過，不能是「我記得是這樣」。九種逐一對 CheckAnalyzer 與
           // ResourceAudit 實際指派的值（2026-12-10 逐行查過）
    public void The_printed_severities_match_what_the_analysers_assign()
    {
        Assert.Equal(FitSeverity.Fail, Rules.DefaultSeverity(FitKind.Overflow));
        Assert.Equal(FitSeverity.Warn, Rules.DefaultSeverity(FitKind.Trimmed));
        Assert.Equal(FitSeverity.Fail, Rules.DefaultSeverity(FitKind.VerticalClip));
        Assert.Equal(FitSeverity.Info, Rules.DefaultSeverity(FitKind.Reflow));
        Assert.Equal(FitSeverity.Warn, Rules.DefaultSeverity(FitKind.Tight));
        Assert.Equal(FitSeverity.Warn, Rules.DefaultSeverity(FitKind.MissingTranslation));
        Assert.Equal(FitSeverity.Fail, Rules.DefaultSeverity(FitKind.PlaceholderMismatch));
        Assert.Equal(FitSeverity.Info, Rules.DefaultSeverity(FitKind.HardCodedText));
        Assert.Equal(FitSeverity.Warn, Rules.DefaultSeverity(FitKind.MissingResourceFile));
    }

    [Fact] // 翻譯完整度那四種沒有像素值，報告裡那幾欄是空的 —— 目錄要分成兩段才不會
           // 讓人以為它們也量了寬度
    public void The_catalogue_separates_measured_width_from_translation_completeness()
    {
        var text = Catalogue();
        var measuredAt = text.IndexOf("width, measured", StringComparison.Ordinal);
        var translationAt = text.IndexOf("translation completeness", StringComparison.Ordinal);
        Assert.True(measuredAt > 0 && translationAt > measuredAt);

        foreach (FitKind k in Enum.GetValues<FitKind>())
        {
            var at = text.IndexOf(FitFinding.KindSlug(k), StringComparison.Ordinal);
            // 量寬度的在第一段、不量的在第二段
            Assert.Equal(Rules.IsMeasured(k), at < translationAt);
        }
    }

    [Fact] // ⚠ 這一條把「認得哪些方言」與「目錄印出哪些」綁成同一份。加一種方言而忘了寫進
           // 目錄，使用者就只能從報告裡偶然看到它 —— 問「你支援什麼」的人看不到
    public void Every_dialect_it_recognises_is_named_in_the_catalogue()
    {
        var text = Catalogue();
        foreach (var (_, name) in XamlFit.Core.Xaml.XamlScanner.ForeignDialects)
            Assert.Contains(name, text, StringComparison.Ordinal);

        // WinUI 不在那張表裡（它跟 WPF 共用命名空間），但照樣要提
        Assert.Contains(XamlFit.Core.Xaml.XamlScanner.WinUiDialect, text, StringComparison.Ordinal);
    }

    [Fact] // 這支只讀 WPF，而目錄要講清楚「讀」與「找到但不分析」是兩件事
    public void The_catalogue_says_which_framework_it_actually_measures()
    {
        var text = Catalogue();
        Assert.Contains("reads", text, StringComparison.Ordinal);
        Assert.Contains("found, named, not analysed", text, StringComparison.Ordinal);
        // 宣稱支援而沒實查過比不支援糟（憲法第 3 條）—— 目錄要寫出理由，不是只寫結論
        Assert.Contains("worse", text, StringComparison.Ordinal);
    }

    [Fact] // ⚠ .axaml 是 Avalonia 的慣用副檔名。收它的理由要寫在目錄裡，不然下一個人會
           // 覺得這支 WPF 工具掃一個非 WPF 的副檔名是多餘的、順手拿掉
    public void The_catalogue_says_both_extensions_are_scanned_and_why()
    {
        var text = Catalogue();
        Assert.Contains(".axaml", text, StringComparison.Ordinal);
        Assert.Contains("wrong folder", text, StringComparison.Ordinal);
    }

    [Fact] // MAUI 是明文不做，不是還沒做 —— 目錄要說得出為什麼，不然它看起來像待辦
    public void The_catalogue_says_maui_is_a_decision_not_a_backlog_item()
    {
        var text = Catalogue();
        Assert.Contains("will not be added", text, StringComparison.Ordinal);
        Assert.Contains("not a backlog item", text, StringComparison.Ordinal);
        // 理由必須是可查核的事實，不是「太難」
        Assert.Contains("FontAutoScalingEnabled", text, StringComparison.Ordinal);
    }

    [Fact] // exit 3 是這支工具的核心防線：它說的是「這次執行證明不了任何事」，不是通過
    public void The_catalogue_explains_exit_three()
    {
        var text = Catalogue();
        Assert.Contains("not trustworthy", text, StringComparison.Ordinal);
        Assert.Contains("proves nothing", text, StringComparison.Ordinal);
        Assert.Contains("different from passing", text, StringComparison.Ordinal);
    }

    [Fact] // 安全邊界可以被設定檔改，所以要講得出它現在是多少，而且要指對設定鍵的名字
    public void The_safety_margin_is_printed_with_the_option_that_changes_it()
    {
        Assert.Contains("is 5% of the slot", Catalogue(), StringComparison.Ordinal);
        Assert.Contains("marginPercent", Catalogue(), StringComparison.Ordinal);

        var w = new StringWriter();
        Rules.Print(w, 12.5);
        Assert.Contains("is 12.5% of the slot", w.ToString(), StringComparison.Ordinal);
    }
}
