using XamlFit.Core.Analysis;
using XamlFit.Core.Report;

namespace XamlFit.Cli;

internal static class BudgetCommand
{
    public static int Run(string[] args)
    {
        var opts = CommonOptions.Parse(args, out var error);
        if (error is not null) { Console.Error.WriteLine(error); return 2; }
        if (opts.ForeignFlag("budget", CommonOptions.CheckOnly) is { } foreign) { Console.Error.WriteLine(foreign); return 2; }
        if (opts.Root is null) { Console.Error.WriteLine("budget needs a root directory"); return 2; }
        if (CommonOptions.LinkedDirectory(opts.Root, "root") is { } linkedRoot) { Console.Error.WriteLine(linkedRoot); return 2; }
        if (!Directory.Exists(opts.Root)) { Console.Error.WriteLine($"not a directory: {CheckDiagnostics.ConsoleSafe(opts.Root)}"); return 2; }

        if (CommonOptions.ApplyConfig(opts) is var cfgCode and not 0) return cfgCode;

        if (Pipeline.Prepare(opts, out var prepareCode) is not { } prepared) return prepareCode;
        var scan = prepared.Scan;

        // 給了 --resx 的話，資源字串「目前有多寬」也算得出來（來源語言的值在中性語言的 .resx 裡）
        var cultures = new List<CultureStrings>(scan.Strings);
        var unreadableTables = new List<UnreadableStringTable>(scan.UnreadableStringTables);
        foreach (var dir in opts.ResxDirs)
        {
            // 設定檔的 resx 是 PR 的一部分：路徑原樣印出去就是一行 CI 指令（2026-12-25 稽核 F11）
            if (CommonOptions.LinkedDirectory(dir, "--resx directory") is { } linkedResx) { Console.Error.WriteLine(linkedResx); return 2; }
            if (!Directory.Exists(dir)) { Console.Error.WriteLine($"--resx directory not found: {CheckDiagnostics.ConsoleSafe(dir)}"); return 2; }
            cultures.AddRange(Pipeline.ReadResx(dir, opts.Root!, unreadableTables));
        }
        // budget 只用來源語言的字串（「目前有多寬」）：讀不進來的譯文照樣講，只有來源語言的會改變答案
        var unreadableThatMatter = Pipeline.UnreadableThatMatter(unreadableTables, opts, translationsMatter: false);
        CheckAnalyzer.MergeByCulture(cultures).TryGetValue(ResxReader.NeutralCulture, out var neutral);

        // 同一排的兄弟也是 .resx 字串時，要有來源語言的值才量得出它們多寬
        if (neutral is { Count: > 0 } && scan.NeighbourTextUses > 0)
            scan = Pipeline.Narrowed(prepared.Scanner.Rescan(opts.DefaultFont, neutral), opts);   // --only 照舊（F303）

        var result = new BudgetAnalyzer(prepared.Fonts, opts.DefaultFont).Analyze(scan, prepared.Chrome.Theme, neutral);
        var s = result.Summary;

        // ===== console =====
        var L = opts.Lang;
        Console.WriteLine(L.Note($"xamlfit budget — {s.Files} XAML file(s), {s.LocalizableSites} localizable text site(s)"));
        Console.WriteLine(L.Note($"  strings            {s.Strings}"));
        Console.WriteLine(L.Note($"    measured         {s.MeasuredStrings}  (a pixel budget was computed)"));
        Console.WriteLine(L.Note($"    wraps            {s.WrappingStrings}  (text wraps freely: no horizontal limit)"));
        Console.WriteLine(L.Note($"    no-declared-limit {s.NoDeclaredLimitStrings}  (no width bound found — NOT a guarantee it cannot clip)"));
        Console.WriteLine(L.Note($"    not-analysed     {s.NotAnalysedStrings}  (a bound exists but could not be resolved)"));
        Console.WriteLine(L.Note($"  sites              {s.LocalizableSites} localizable, {s.SymbolOnlySites} symbol-only (skipped)"));
        Console.WriteLine(L.Note($"    measured         {s.MeasuredSites}"));
        Console.WriteLine(L.Note($"    blocked          {s.BlockedSites}  (a bound exists but could not be resolved)"));
        Console.WriteLine(L.Note($"    no width bound   {s.NoDeclaredLimitSites}"));
        Console.WriteLine(L.Note($"    in a template    {s.InTemplateSites}  (width is decided where the template is used)"));
        if (s.DrawnByWindowsSites > 0)
            Console.WriteLine(L.Note($"    drawn by Windows {s.DrawnByWindowsSites}  (window titles: the title bar is not modeled)"));
        Console.WriteLine(L.Note($"  resolution         {s.Resolution:F1}%  (measured ÷ (measured + blocked))"));
        Console.WriteLine(L.Note($"  coverage           {s.Coverage:F1}%  (of all localizable sites, informational)"));
        if (s.Suppressed > 0) Console.WriteLine(L.Note($"  suppressed         {s.Suppressed}"));

        Pipeline.PrintBlindSpots(scan, s, L);
        Pipeline.PrintUnreadableStringTables(unreadableTables, L);
        Pipeline.PrintBlockedReasons(s, lang: L);

        // 最擠的幾個 —— 英文就只剩幾 px 的位置是還沒翻譯就在倒數的地雷
        var tight = result.Budgets
            .Where(b => b.HeadroomPx is not null)
            .OrderBy(b => b.HeadroomPx)
            .Take(10)
            .ToList();

        if (tight.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine(L.Note("tightest slots (headroom before translation):"));
            foreach (var b in tight)
                Console.WriteLine($"  {b.HeadroomPx,7:F1} px   {Pipeline.Column(b.Text, 28)}  {CheckDiagnostics.ConsoleSafe(b.BindingSite ?? "")}" +
                                  (b.HeadroomPx < 0 ? L.Note("   ← does not fit even now, before translation")
                                   : b.FitsWhenExpanded == false ? L.Note("   ← will not fit when translated") : ""));
        }

        // ===== 退出碼 =====
        // **先決定、後印**。JSON 報告要帶這個數字（`exitCode`），而報告是在下面幾行寫出去的；
        // 另外存一個 .exit 檔的話，這一輪跑掛掉的時候那個檔會留著上一輪的值，
        // 然後語料比對照樣說「沒有差異」—— 假綠燈。印訊息的位置沒動，輸出順序不變。
        //
        // exit 3：工具不准在只看到一小部分的情況下讓 CI 綠燈。
        //
        // ⚠ 閘門看的是 Resolution 不是 Coverage。Coverage 的分母含「查不到上界」的位置，
        //   那是靜態分析的天花板，任何版本都一樣 —— 拿它當閘門會對每個專案開火，
        //   而永遠開火的閘門會被關掉。
        var noSites = s.LocalizableSites == 0;
        var belowFloor = !noSites && s.Resolution < opts.MinCoverage;
        // ⚠ 幾乎整個專案都是別的方言：剩下那幾個檔量得出來，不代表這個答案講得了這個專案。
        //   Resolution 對這件事是瞎的（不是 WPF 的檔不進分子也不進分母），所以要另外擋。
        //   實查（2026-12-16，XamlFit 55 個語料專案 ＋ XamlA11y 55 個）：外來檔佔 100% 的有 8 個、
        //   都已經是 exit 3；把線畫在「看得懂的不到 10%」只多擋到 1 個（avalonia：591 個檔裡
        //   588 個是 Avalonia，整個答案建立在 1 個量到的字串上，卻回 exit 0）。
        //   線再往下拉會擋到 powertoys、scottplot 這種真的混用、WPF 那半邊答得出來的專案 ——
        //   而永遠開火的閘門會被關掉。
        //   ⚠ 看整個專案（--only 之前的非 WPF 檔數），不看 s.AnalysedShare：那個的分子被 --only 縮過、分母沒有（F301）
        var share = prepared.AnalysedShareBeforeOnly(s.Files);
        var mostlyForeign = s.Files > 0 && share < CommonOptions.MinAnalysedShare;
        // 來源語言的字串表讀不進來：資源字串的「目前有多寬」整批是用缺了的表算的
        var unreadable = unreadableThatMatter.Count > 0;
        // 讀不進來的 XAML 太多（跟 check 同一道門；budget 的 --min-coverage 預設 0，所以只在設了下限時開火）
        var unparsed = CommonOptions.MostlyUnparsed(s.Files, prepared.ParseErrorsBeforeOnly, opts.MinCoverage, opts.Lang);
        var exitCode = noSites || belowFloor || mostlyForeign || unreadable || unparsed is not null ? 3 : 0;

        if (opts.CsvPath is not null)
        {
            if (!Pipeline.TryWrite(opts.CsvPath, BudgetReport.ToCsv(result, neutralizeFormulas: !opts.CsvRaw))) return 2;
            Console.WriteLine($"\nwrote {CheckDiagnostics.ConsoleSafe(opts.CsvPath)}");
        }

        if (opts.JsonPath is not null)
        {
            if (!Pipeline.TryWrite(opts.JsonPath, BudgetReport.ToJson(result, CommonOptions.ToolVersion(), exitCode,
                    [.. unreadableTables.Select(t => t.File)]))) return 2;
            Console.WriteLine($"wrote {CheckDiagnostics.ConsoleSafe(opts.JsonPath)}");
        }

        if (opts.SitesPath is not null)
        {
            if (!Pipeline.TryWrite(opts.SitesPath, BudgetReport.SitesCsv(scan, neutralizeFormulas: !opts.CsvRaw))) return 2;
            Console.WriteLine($"wrote {CheckDiagnostics.ConsoleSafe(opts.SitesPath)}");
        }

        if (mostlyForeign)
            Console.Error.WriteLine("\n" + CommonOptions.MostlyForeign(share, s.Files, opts.Lang));
        else if (unparsed is not null)
            Console.Error.WriteLine("\n" + unparsed);
        else if (unreadable)
            Console.Error.WriteLine("\n" + Pipeline.UnreadableStringTablesReason(unreadableThatMatter.Count, opts.Lang));
        else if (noSites)
            Console.Error.WriteLine("\n" + opts.Lang.Note("no localizable text sites found — result is not trustworthy"));
        else if (belowFloor)
            Console.Error.WriteLine(
                "\n" + opts.Lang.Note($"resolution {s.Resolution:F1}% is below --min-coverage {opts.MinCoverage:F0}% — result is not trustworthy"));

        return exitCode;
    }
}
