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
    private static string Catalogue(XamlFit.Core.Report.Lang? lang = null)
    {
        var w = new StringWriter();
        Rules.Print(w, 5, lang ?? XamlFit.Core.Report.Lang.En);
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
            // 新增一種判定而只寫了英文說明，這裡會紅 —— 那一句會默默照英文印，
            // 而只有讀中文的使用者看得到，他們會以為那一行本來就是英文
            Assert.NotEqual("", doc.ShortZh);
            Assert.NotEqual(doc.Short, doc.ShortZh);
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
        // UWP 讀哪幾套樣式也要講：只寫「UWP」的話，用 WinUI 2.6 的人會以為自己被量了
        Assert.Contains("WinUI 2.7 / 2.8", text, StringComparison.Ordinal);
        Assert.Contains("other WinUI 2 versions", text, StringComparison.Ordinal);
    }

    [Fact] // 這支只讀 WPF，而目錄要講清楚「讀」與「找到但不分析」是兩件事
    public void The_catalogue_says_which_framework_it_actually_measures()
    {
        var text = Catalogue();
        Assert.Contains("reads", text, StringComparison.Ordinal);
        Assert.Contains("found, named, not analysed", text, StringComparison.Ordinal);
        // Avalonia 要宣告字型才分析：目錄要說出要寫哪一格，不然使用者只看得到「不分析」
        Assert.Contains("reads when declared", text, StringComparison.Ordinal);
        Assert.Contains("avalonia.defaultFontFamily", text, StringComparison.Ordinal);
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
        Rules.Print(w, 12.5, XamlFit.Core.Report.Lang.En);
        Assert.Contains("is 12.5% of the slot", w.ToString(), StringComparison.Ordinal);

        var zhW = new StringWriter();
        Rules.Print(zhW, 12.5, XamlFit.Core.Report.Lang.ZhHant);
        Assert.Contains("位子的 12.5%", zhW.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// 目錄逐行都要翻到。
    ///
    /// 做法是**比對兩種語言的輸出**，而不是挑幾句來看：兩邊一模一樣的那些行，必須全部是
    /// 對齊的那幾欄（slug ＋ 判定 ＋ `[json only]`，與框架名那兩列的右半）—— 那些刻意不翻，
    /// 因為它們是識別字，而且中文是雙寬字、翻了欄就歪了。
    ///
    /// ⚠ 這個形狀是刻意選的：加一段英文而忘了中文，那一段在兩邊會**一模一樣**，於是這條紅。
    /// 寫成「挑幾句英文確認不見了」的話，新加的那一段永遠不在那張清單上。
    /// ⚠ 也不要改成「行數要一樣」：兩種語言各自折行，行數本來就可以不同。
    /// </summary>
    [Fact]
    public void The_catalogue_is_translated_line_by_line()
    {
        static List<string> Lines(XamlFit.Core.Report.Lang lang) =>
            [.. Catalogue(lang).Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0)];

        var english = Lines(XamlFit.Core.Report.Lang.En);
        var chinese = Lines(XamlFit.Core.Report.Lang.ZhHant);
        Assert.True(english.Count > 35, $"目錄只有 {english.Count} 行 -- 接線是不是變了？");

        var slugs = Enum.GetValues<FitKind>().Select(FitFinding.KindSlug).ToArray();
        foreach (var line in english.Intersect(chinese, StringComparer.Ordinal))
            Assert.True(slugs.Any(s => line.Contains(s, StringComparison.Ordinal))
                        || line.Contains("WPF", StringComparison.Ordinal),
                $"這一行兩種語言一模一樣，而它不是對齊的那幾欄 —— 中文漏了：{line}");

        // 識別字在中文那一份照舊是它們本來的樣子
        var zh = string.Join("\n", chinese);
        foreach (var s in slugs) Assert.Contains(s, zh, StringComparison.Ordinal);
        Assert.Contains("[json only]", zh, StringComparison.Ordinal);
        Assert.Contains("marginPercent", zh, StringComparison.Ordinal);
        Assert.Contains("FontAutoScalingEnabled", zh, StringComparison.Ordinal);
    }

    [Fact] // ⚠ SARIF 進 GitHub 的 Security tab，是給程式讀的 —— --lang 不能動它
    public void The_sarif_descriptions_stay_english_whatever_the_language_is()
    {
        foreach (var (_, shortText, fullText) in Rules.SarifKinds)
        {
            var doc = Rules.Catalogue.Single(r => r.Short == shortText);
            Assert.Equal(doc.Short, shortText);
            Assert.Equal(doc.Full, fullText);
            Assert.Equal(doc.Short, doc.ShortIn(XamlFit.Core.Report.Lang.En));
            Assert.NotEqual(shortText, doc.ShortIn(XamlFit.Core.Report.Lang.ZhHant));
        }
    }
}
