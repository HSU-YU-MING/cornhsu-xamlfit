using XamlFit.Core.Analysis;
using XamlFit.Core.Report;

namespace XamlFit.Cli;

internal static class CheckCommand
{
    /// <summary>
    /// 一次 check 最多量幾個語言（2026-12-25 稽核 F53）。Windows 的顯示語言約一百一十種，真實專案多半幾十種；
    /// 五百是它的好幾倍，再多就是有人在灌語言檔。
    /// </summary>
    internal const int MaxCultures = 500;

    public static int Run(string[] args)
    {
        var opts = CommonOptions.Parse(args, out var error);
        if (error is not null) { Console.Error.WriteLine(error); return 2; }
        if (opts.ForeignFlag("check", CommonOptions.BudgetOnly) is { } foreign) { Console.Error.WriteLine(foreign); return 2; }
        if (opts.Root is null) { Console.Error.WriteLine("check needs a root directory"); return 2; }
        if (CommonOptions.LinkedDirectory(opts.Root, "root") is { } linkedRoot) { Console.Error.WriteLine(linkedRoot); return 2; }
        if (!Directory.Exists(opts.Root)) { Console.Error.WriteLine($"not a directory: {CheckDiagnostics.ConsoleSafe(opts.Root)}"); return 2; }

        // check 是閘門，所以可解析率下限預設是 60（budget 是匯出，預設 0）
        if (!opts.WasGiven("--min-coverage")) opts.MinCoverage = 60;

        // --culture 只挑譯文，而 --source-only 一份譯文都不看：以前 --culture 被默默忽略，
        // 使用者以為檢查了那個語言（2026-12-24 稽核）。
        // ⚠ 排在套用設定檔之前：這裡只擋命令列上的 --culture。設定檔的 "cultures" 是預設值，
        //   命令列的 --source-only 本來就該蓋過它，不然有寫 cultures 的專案就永遠不能用 --source-only。
        if (opts.SourceOnly && opts.Cultures.Count > 0)
        {
            Console.Error.WriteLine("--culture and --source-only cannot be combined: --source-only checks no translation, " +
                "so there is no culture to pick");
            return 2;
        }

        // --write-baseline 只做一件事：記下這一次的全部發現。2026-12-24 稽核之前，配 --baseline 時舊 baseline
        // 被默默忽略、配報告旗標時報告一份都沒寫，兩種都 exit 0。四支同一套：組合不合理就是用法錯誤（exit 2），
        // 在讀任何東西之前就擋 —— 不要跑完才說。
        // ⚠ 這三道排在套用設定檔之前（2026-12-26 攻擊面分析 F205：以前在讀設定檔之後，--source-only 配 --pseudo
        //   甚至在掃完整個專案、讀完字串表之後才說）。三個旗標設定檔都設不到（FitConfig 沒有這幾個鍵），所以先擋不會漏掉什麼。
        if (opts.WriteBaselinePath is not null && opts.BaselinePath is not null)
        {
            Console.Error.WriteLine("--write-baseline and --baseline cannot be combined: the new baseline records every finding, " +
                "so filtering by the old one first would leave the known ones out of it");
            return 2;
        }
        if (opts.WriteBaselinePath is not null && ((opts.JsonPath ?? opts.MdPath ?? opts.SarifPath) is not null || opts.MsBuild))
        {
            Console.Error.WriteLine("--write-baseline writes only the baseline: run --json, --md, --sarif or --msbuild separately");
            return 2;
        }
        if (opts.SourceOnly && opts.Pseudo)
        { Console.Error.WriteLine("--source-only and --pseudo cannot be combined"); return 2; }

        // ⚠ 設定檔要在「必填參數檢查」**之前**套用。
        //   反過來的話，設定檔裡寫了 resx 也永遠不會生效 —— 檢查會先把人擋掉。
        if (CommonOptions.ApplyConfig(opts) is var cfgCode and not 0) return cfgCode;

        // 設定檔的 resx 是 PR 的一部分：路徑原樣印出去就是一行 CI 指令（2026-12-25 稽核 F2）
        foreach (var dir in opts.ResxDirs)
        {
            if (CommonOptions.LinkedDirectory(dir, "--resx directory") is { } linkedResx) { Console.Error.WriteLine(linkedResx); return 2; }
            if (!Directory.Exists(dir)) { Console.Error.WriteLine($"--resx directory not found: {CheckDiagnostics.ConsoleSafe(dir)}"); return 2; }
        }

        // baseline 常是 commit 在 repo 裡的檔（README 的 Action 範例）：PR 把它換成連結就讀到 runner 上別的檔（F201）。
        // 先問連結、再問存在 —— File.Exists 會跟著連結走
        if (opts.BaselinePath is not null && CommonOptions.LinkedInput(opts.BaselinePath, "--baseline", opts.Root) is { } linkedBaseline)
        { Console.Error.WriteLine(linkedBaseline); return 2; }
        if (opts.BaselinePath is not null && !File.Exists(opts.BaselinePath))
        { Console.Error.WriteLine($"baseline not found: {CheckDiagnostics.ConsoleSafe(opts.BaselinePath)}"); return 2; }

        if (Pipeline.Prepare(opts, out var prepareCode, XamlFit.Core.Layout.RowSharing.Preceding) is not { } prepared) return prepareCode;
        var scan = prepared.Scan;

        // ===== 字串表：.resx 加上掃描時找到的 XAML 字串字典 =====
        var cultures = new List<CultureStrings>(scan.Strings);
        // 讀不進來的字串表（.resx 在這裡讀、.resw 掃描時讀）：講出來，而且會改變答案的那些擋成不可信
        var unreadableTables = new List<UnreadableStringTable>(scan.UnreadableStringTables);
        foreach (var dir in opts.ResxDirs)
        {
            var before = unreadableTables.Count;
            var found = Pipeline.ReadResx(dir, opts.Root!, unreadableTables);
            if (found.Count == 0 && unreadableTables.Count == before) Console.Error.WriteLine($"no .resx files under {CheckDiagnostics.ConsoleSafe(dir)}");
            cultures.AddRange(found);
        }

        // ⚠ 什麼字串表都沒有、又不是 --pseudo：使用者多半是忘了給 --resx。
        //   照樣跑下去只會檢查寫死的文字然後亮綠燈，看起來像「譯文檢查過了」。
        if (opts.SourceOnly)
            cultures = cultures.Where(c => c.Culture == ResxReader.NeutralCulture).ToList();

        if (!opts.Pseudo && !opts.SourceOnly && cultures.Count == 0)
        {
            Console.Error.WriteLine(
                "check needs translations: pass --resx <dir>, set \"resx\" in xamlfit.config.json, " +
                "keep XAML string dictionaries (<sys:String x:Key=…>) under <root>, " +
                "use --pseudo to simulate expansion, or --source-only to check just the source-language text");
            return 2;
        }

        if (opts.Cultures.Count > 0 && !opts.SourceOnly)
        {
            var available = cultures.Select(c => c.Culture).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            // 那個語言的字串表在、只是讀不進來：不是「沒有那個語言」（exit 2），是沒檢查到（下面的閘門擋成 exit 3、點名檔案）
            var unknown = opts.Cultures.Where(c => !available.Contains(c, StringComparer.OrdinalIgnoreCase)
                                                   && !unreadableTables.Any(t => t.Culture.Equals(c, StringComparison.OrdinalIgnoreCase))).ToList();
            if (unknown.Count > 0)
            {
                // 語言碼可以來自設定檔的 cultures（PR 的一部分）與字串表的檔名：逃掉再印（2026-12-25 稽核 F3）
                Console.Error.WriteLine(
                    $"--culture {CheckDiagnostics.ConsoleSafe(string.Join(", ", unknown))}: no string table for it. Found: " +
                    CheckDiagnostics.ConsoleSafe(string.Join(", ", available.Where(c => c != ResxReader.NeutralCulture).DefaultIfEmpty("(none)"))));
                return 2;
            }

            // ⚠ 中性語言一定要留著：它是來源字串，--pseudo 與「目前有多寬」都靠它。
            //   第一版的篩選把它一起濾掉，於是 `--pseudo --culture de` 量到 0 筆。
            cultures = cultures
                .Where(c => c.Culture == ResxReader.NeutralCulture
                            || opts.Cultures.Contains(c.Culture, StringComparer.OrdinalIgnoreCase))
                .ToList();
        }

        CheckAnalyzer.MergeByCulture(cultures).TryGetValue(ResxReader.NeutralCulture, out var neutral);

        // 同一排的兄弟也是 .resx 字串時，要有來源語言的值才量得出它們多寬
        if (neutral is { Count: > 0 } && scan.NeighbourTextUses > 0)
            scan = Pipeline.Narrowed(prepared.Scanner.Rescan(opts.DefaultFont, neutral), opts);   // --only 照舊（F303）

        var budget = new BudgetAnalyzer(prepared.Fonts, opts.DefaultFont).Analyze(scan, prepared.Chrome.Theme, neutral);

        var neutralTables = cultures.Where(c => c.Culture == ResxReader.NeutralCulture).ToList();
        var byCulture = CheckAnalyzer.MergeByCulture(cultures);

        var measurableInSource = scan.Sites.Where(s => s.Width.IsMeasurable).Select(s => s.Location).ToHashSet(StringComparer.Ordinal);

        var parts = new List<CheckResult>
        {
            // 來源語言自己（--pseudo 也在這裡：拿來源字串去膨脹）
            new CheckAnalyzer(prepared.Fonts, opts.DefaultFont, opts.MarginPercent)
                .Analyze(scan, budget, neutralTables, opts.Pseudo),
        };

        // ⚠ 每個語言各掃一次，理由有兩個（都是 LayoutOracle 實測出來的）：
        //   1. 沒寫 FontFamily 的文字用「系統訊息字型」畫，而它跟著 Windows 的語言走（見 CultureFonts）。
        //   2. 同一排的兄弟也是在地化字串時，留給這個位置的寬度取決於兄弟**在那個語言**有多寬。
        //   兩者都不成立時（同一支字型、版面不依賴兄弟的文字）沿用同一次掃描。
        var unmeasuredCultures = new List<(string Font, string Cultures)>();
        var scansByFont = new Dictionary<string, XamlFit.Core.Xaml.ScanResult>(StringComparer.OrdinalIgnoreCase)
        {
            [opts.DefaultFont] = scan,
        };

        // ⚠ 2026-12-25 稽核 F53：底下每個語言重掃整個專案一次（同一排有資源字串的兄弟時），而語言數是 PR 決定的 ——
        //   每個 `Strings.<代號>.xaml` 都是一個語言。兩千個一鍵的字典就是把專案重掃兩千次，CI 卡好幾個小時。
        //   上限以上不量，說明為什麼、exit 3（結果不可信），用 --culture 挑要檢查的語言就過得去。
        if (!opts.Pseudo && byCulture.Keys.Count(c => c != ResxReader.NeutralCulture) is var cultureCount and > MaxCultures)
        {
            Console.Error.WriteLine($"{cultureCount} languages have a string table (more than {MaxCultures}): measuring the project once per language " +
                                    "would take too long, so none was checked — pass --culture to pick the languages to check — result is not trustworthy");
            return 3;
        }

        if (!opts.Pseudo)
        {
            foreach (var culture in byCulture.Keys
                         .Where(c => c != ResxReader.NeutralCulture)
                         .OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
            {
                var font = CultureFonts.DefaultFor(culture, opts.DefaultFontByCulture) ?? opts.DefaultFont;

                if (prepared.Fonts.Resolve(font, 400, XamlFit.Core.Fonts.FontStyleKind.Normal, font).Chain.Count == 0)
                {
                    unmeasuredCultures.Add((font, culture));
                    continue;
                }

                XamlFit.Core.Xaml.ScanResult localized;
                var language = opts.ElementLanguageFollowsCulture ? culture : null;
                if (scan.NeighbourTextUses > 0 || language is not null)
                    localized = Pipeline.Narrowed(prepared.Scanner.Rescan(font, Pipeline.Overlay(neutral, byCulture[culture]), language), opts);
                else if (!scansByFont.TryGetValue(font, out localized!))
                    scansByFont[font] = localized = Pipeline.Narrowed(prepared.Scanner.Rescan(font, null), opts);

                parts.Add(new CheckAnalyzer(prepared.Fonts, font, opts.MarginPercent)
                    .Analyze(localized, budget,
                        [.. neutralTables, .. cultures.Where(c => c.Culture.Equals(culture, StringComparison.OrdinalIgnoreCase))],
                        pseudo: false, judgeSource: false, measurableInSource,
                        cultureFontDiffers: !string.Equals(font, opts.DefaultFont, StringComparison.OrdinalIgnoreCase)));
            }
        }

        var result = CheckAnalyzer.Merge(parts);

        // ===== 翻譯完整度（0.5.0）：漏鍵、佔位字對不上、寫死的字 —— 看字串表本身，不量寬度 =====
        // 只在有譯文時：--source-only 已經把譯文濾掉，--pseudo 本來就沒有譯文
        if (!opts.Pseudo && !opts.SourceOnly)
        {
            var rootFull = Path.GetFullPath(opts.Root);
            // .resx 的路徑相對於目前目錄（或設定檔），XAML 字串字典的已經是掃描根相對 —— 報告一律寫掃描根相對，跟 XAML 的位置一樣
            string Relativize(string file)
            {
                if (!file.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)) return file;
                try
                {
                    var full = Path.GetFullPath(file);
                    var rel = Path.GetRelativePath(rootFull, full);
                    return (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel) ? full : rel).Replace('\\', '/');
                }
                catch (Exception) { return file.Replace('\\', '/'); }
            }
            result = CheckAnalyzer.WithExtra(result, TranslationCompleteness.Analyze(cultures, scan.Sites, Relativize));
        }

        var all = result.Findings;

        // ===== baseline =====
        // ⚠ --write-baseline 在下面、退出碼算出來之後才寫：以前寫在這裡，在任何「不可信」的閘門之前，
        //   於是一次什麼都沒看到的執行會把「沒有已知問題」記成 baseline、exit 0（2026-12-24 稽核）。
        var reported = all;
        var baselined = 0;
        if (opts.BaselinePath is not null)
        {
            try
            {
                var known = Baseline.Parse(File.ReadAllText(opts.BaselinePath)).AsSet();
                reported = all.Where(f => !known.Contains(f.BaselineKey)).ToList();
                baselined = all.Count - reported.Count;
            }
            // ⚠ System.Text.Json 的訊息帶著檔案裡的屬性名（JsonPath），而 baseline 是 commit 在 repo 裡的（2026-12-25 稽核 F29）
            catch (Exception ex) { Console.Error.WriteLine($"cannot read baseline: {CheckDiagnostics.ConsoleSafe(ex.Message)}"); return 2; }
        }

        // ===== console =====
        var s = result.Summary;
        var L = opts.Lang;   // 預設英文；JSON／SARIF／MSBuild 不經過它
        Console.WriteLine(L.Note($"xamlfit check — {s.Budget.Files} XAML file(s), {s.Budget.MeasuredSites} measurable text site(s)"));
        Console.WriteLine(L.Note(opts.Pseudo
            ? "  mode             pseudo (simulated expansion — reports risk, never fails the build)"
            : $"  cultures         {(s.Cultures.Count > 0 ? CheckDiagnostics.ConsoleSafe(string.Join(", ", s.Cultures)) : L.Note("(none — only the source language was checked)"))}"));
        Console.WriteLine(L.Note($"  default font     {CheckDiagnostics.ConsoleSafe(opts.DefaultFont)} {opts.DefaultSize:G}  (used where XAML sets no FontFamily; WPF takes it from the Windows display language)"));
        if (opts.AvaloniaFont is { } avaloniaFont)
            Console.WriteLine(L.Note($"  avalonia font    {CheckDiagnostics.ConsoleSafe(avaloniaFont)} 14, SimpleTheme 12  (declared in the config; widths rounded up to whole pixels)"));
        if (scan.Sites.Any(x => x.Platform == XamlFit.Core.Xaml.XamlScanner.WinUi3Dialect))
            Console.WriteLine(L.Note($"  winui font       {Pipeline.WinUiFont} {Pipeline.WinUiFontSize:G}  (WinUI 3's default theme; widths rounded up to whole pixels)"));
        if (scan.Sites.Any(x => x.Platform is { } p && p != XamlFit.Core.Xaml.XamlScanner.WinUi3Dialect && XamlFit.Core.Xaml.XamlScanner.IsWinUiFamily(p)))
            Console.WriteLine(L.Note($"  uwp font         {Pipeline.WinUiFont} {Pipeline.WinUiFontSize:G}  (UWP's system styles and WinUI 2; widths rounded up to whole pixels)"));
        Console.WriteLine(L.Note($"  measurements     {s.Measurements}" +
                          (opts.Pseudo ? "" : $"  ({s.TranslatedMeasurements} translated, {s.Measurements - s.TranslatedMeasurements} source-language)")));

        if (s.Unreliable > 0)
        {
            Console.Error.WriteLine(
                L.Note($"  !! {s.Unreliable} measurement(s) were NOT judged because the width cannot be trusted:"));
            foreach (var (culture, reason, count) in s.UnreliableReasons.Take(6))
                // 原因可以帶度量檔裡的家族名（PR 改得到）與 XAML 的屬性值：逃掉再印（2026-12-25 稽核 F6）
                Console.Error.WriteLine($"       {count,5}  [{CheckDiagnostics.ConsoleSafe(culture)}] {CheckDiagnostics.ConsoleSafe(reason)}");
            if (s.UncoveredCodepoints.Count > 0)
                Console.Error.WriteLine(
                    L.Note("       characters with no metrics: ") +
                    string.Join(", ", s.UncoveredCodepoints.Take(10).Select(u => $"U+{u.Codepoint:X4} ×{u.Count}")) +
                    (s.UncoveredCodepoints.Count > 10 ? ", …" : "") +
                    L.Note($"  (export the font WPF falls back to for them: {string.Join(", ", XamlFit.Core.Fonts.FontFallback.SuggestFor(
                        s.UncoveredCodepoints.Take(10).Select(u => u.Codepoint), opts.SourceElementLanguage))})"));
        }
        if (s.Placeholders > 0)
            Console.WriteLine(L.Note($"  not judged       {s.Placeholders}  (format placeholders like {{0}}: the displayed length depends on run-time values)"));
        if (s.NoSourceText > 0)
            Console.Error.WriteLine(
                L.Note($"  !! {s.NoSourceText} resource string(s) have no source text to expand " +
                "(pass --resx pointing at the neutral-culture .resx)"));
        if (s.MissingTranslations > 0) Console.WriteLine(L.Note($"  missing strings  {s.MissingTranslations}  (key has no value in that culture)"));
        if (s.Suppressed > 0) Console.WriteLine(L.Note($"  suppressed       {s.Suppressed}"));
        if (baselined > 0) Console.WriteLine(L.Note($"  in baseline      {baselined}"));
        Console.WriteLine(L.Note($"  resolution       {s.Budget.Resolution:F1}%  ({s.Budget.MeasuredSites} measured, {s.Budget.BlockedSites} blocked; " +
                          $"{s.Budget.NoDeclaredLimitSites} with no width bound, {s.Budget.InTemplateSites} in templates" +
                          (s.Budget.DrawnByWindowsSites > 0 ? $" and {s.Budget.DrawnByWindowsSites} window titles drawn by Windows" : "") + " are not checked)"));

        Pipeline.PrintBlindSpots(scan, s.Budget, L);
        Pipeline.PrintUnreadableStringTables(unreadableTables, L);
        var unreadableThatMatter = Pipeline.UnreadableThatMatter(unreadableTables, opts, translationsMatter: true);

        // ⚠ 用 baseline 時要說清楚幾筆是新的：實際用在 QuillNest 時，摘要寫著「overflow 2」而退出碼是 0，看起來互相矛盾
        foreach (var kind in new[] { "overflow", "vertical-clip", "trimmed", "tight", "reflow", "placeholder-mismatch", "missing-translation", "hard-coded-text" })
            if (s.Counts.TryGetValue(kind, out var n) && n > 0)
            {
                var fresh = reported.Count(f => FitFinding.KindSlug(f.Kind) == kind);
                // 第二支只有判定代號與數字，沒有散文：刻意不走翻譯（表裡不放恆等條目）
                Console.WriteLine(baselined > 0
                    ? L.Note($"    {kind,-14} {n}  ({fresh} new, {n - fresh} already in the baseline)")
                    : $"    {kind,-14} {n}");
            }

        if (reported.Count > 0)
        {
            Console.WriteLine();
            foreach (var f in reported.Take(40))
            {
                Console.WriteLine(
                    $"  {FitFinding.SeveritySlug(f.Severity),-4} {FitFinding.KindSlug(f.Kind),-13} " +
                    $"[{CheckDiagnostics.ConsoleSafe(f.Culture)}] {CheckDiagnostics.ConsoleSafe(f.Site)}" +
                    (f.IsFit ? "" : $"  {CheckDiagnostics.ConsoleSafe(f.Key)}"));
                Console.WriteLine(
                    $"       {Pipeline.Trunc(f.Text, 60)}");
                Console.WriteLine(f.IsFit
                    ? L.Note($"       needs {f.ActualPx:F1} px, has {f.LimitPx:F1} px" +
                             (f.OverflowPx > 0 ? $" — over by {f.OverflowPx:F1} px" : "")) +
                      // Warning 會帶 XAML 的屬性值（讀不懂的 Width="…"）：跟下一行一樣逃掉（2026-12-25 稽核 F22）
                      (f.Warning is not null ? $"  ({CheckDiagnostics.ConsoleSafe(L.Message(f.Warning))})" : "")
                    : $"       {CheckDiagnostics.ConsoleSafe(L.Message(f.Warning ?? ""))}");
            }
            if (reported.Count > 40) Console.WriteLine(L.Note($"  … and {reported.Count - 40} more"));
        }

        // ⚠ 退出碼要先算出來：MSBuild 的 XF0003（結果不可信）需要它，
        //   而那一行必須跟其他診斷一起出現在同一次輸出裡。
        // --pseudo 報的是風險不是事實，永遠不擋 build：沒有任何一筆是「過了閘門」（MSBuild 全部是 warning）
        var gate = opts.Pseudo ? NeverGated : opts.FailOn == "warn" ? FitSeverity.Warn : FitSeverity.Fail;
        var exitCode = DecideExit(s, reported, opts, gate, unreadableThatMatter.Count, prepared);

        // 某個語言的系統字型沒有度量：那個語言整批沒檢查，不能當成通過
        // ⚠ 字型名來自設定檔（defaultFontByCulture／defaultFontFamily）、語言碼來自設定檔與字串表的檔名 ——
        //   兩個都是 PR 改得到的，逃掉再印（2026-12-25 稽核 F4）
        foreach (var (font, names) in unmeasuredCultures
                     .GroupBy(u => u.Font, StringComparer.OrdinalIgnoreCase)
                     .Select(g => (CheckDiagnostics.ConsoleSafe(g.Key), CheckDiagnostics.ConsoleSafe(string.Join(", ", g.Select(u => u.Cultures))))))
            Console.Error.WriteLine(
                "\n" + L.Note($"{names}: NOT checked. Text without an explicit FontFamily is drawn with '{font}' on that " +
                $"language's Windows, and the metrics file has no such font. Export it " +
                $"(xamlfit fonts export --family \"{font}\" --merge), leave the culture out with --culture, " +
                "or map it to another font under \"defaultFontByCulture\" in xamlfit.config.json."));
        if (unmeasuredCultures.Count > 0 && exitCode is 0 or 1) exitCode = 3;

        if (opts.WriteBaselinePath is not null)
        {
            // 不可信的結果不能變成 baseline：它會把「沒看到」記成「沒有已知問題」，之後每一次都拿它當基準
            if (exitCode == 3)
            {
                Console.Error.WriteLine(L.Note("baseline not written: the result is not trustworthy (see above) — fix that first"));
                return 3;
            }
            if (!Pipeline.TryWrite(opts.WriteBaselinePath,
                    Baseline.FromFindings(all, DateOnly.FromDateTime(DateTime.Now)).ToJson())) return 2;
            Console.WriteLine($"wrote baseline with {all.Count} known finding(s) → {CheckDiagnostics.ConsoleSafe(opts.WriteBaselinePath)}");
            return 0;
        }

        if (opts.JsonPath is not null)
        {
            if (!Pipeline.TryWrite(opts.JsonPath, CheckReport.ToJson(result, reported, CommonOptions.ToolVersion(), exitCode,
                    [.. unreadableTables.Select(t => t.File)]))) return 2;
            Console.WriteLine($"\nwrote {CheckDiagnostics.ConsoleSafe(opts.JsonPath)}");
        }

        if (opts.SarifPath is not null)
        {
            if (!Pipeline.TryWrite(opts.SarifPath, CheckDiagnostics.ToSarif(reported, CommonOptions.ToolVersion()))) return 2;
            Console.WriteLine($"wrote {CheckDiagnostics.ConsoleSafe(opts.SarifPath)}");
        }

        if (opts.MdPath is not null)
        {
            var notChecked = unmeasuredCultures
                .GroupBy(u => u.Font, StringComparer.OrdinalIgnoreCase)
                .Select(g => (string.Join(", ", g.Select(u => u.Cultures)), g.Key))
                .ToList();
            if (!Pipeline.TryWrite(opts.MdPath, CheckMarkdown.ToMarkdown(result, reported, exitCode, baselined,
                    [.. scan.ParseErrorFiles, .. unreadableTables.Select(t => t.File)], notChecked, L))) return 2;
            Console.WriteLine($"wrote {CheckDiagnostics.ConsoleSafe(opts.MdPath)}");
        }

        // MSBuild 的診斷走 stdout，Exec 才逐行抓得到
        if (opts.MsBuild)
            Console.Write(CheckDiagnostics.ToMsBuild(reported, opts.Root, gate, exitCode));

        return exitCode;
    }

    /// <summary>
    /// 退出碼契約。⚠ 判定順序就是語意：**「結果不可信」排在「有沒有 finding」前面** ——
    /// 只看到三成就說「沒問題」是謊報健康。
    /// </summary>
    /// <summary>比 <see cref="FitSeverity.Fail"/> 還高一級：沒有任何發現會到這裡（--pseudo 用）。</summary>
    private const FitSeverity NeverGated = FitSeverity.Fail + 1;

    private static int DecideExit(
        CheckSummary s, IReadOnlyList<FitFinding> reported, CommonOptions opts, FitSeverity gate, int unreadableTables, Prepared prepared)
    {
        var L = opts.Lang;

        // ⚠ 幾乎整個專案都是別的方言 —— 要擋，而且要**擋在最前面**：
        //   後面每一道門（沒有位置、Resolution、量到 0 筆）都會先講出一個比較細的理由，
        //   而使用者真正該知道的是「你拿錯工具了」。Resolution 對這件事是瞎的，
        //   理由與那個 10% 怎麼來的寫在 BudgetCommand 的閘門那一段。
        // ⚠ 看整個專案（--only 之前的非 WPF 檔數），不看摘要的 AnalysedShare：那個的分子被 --only 縮過、分母沒有（F301）
        var share = prepared.AnalysedShareBeforeOnly(s.Budget.Files);
        if (s.Budget.Files > 0 && share < CommonOptions.MinAnalysedShare)
        {
            Console.Error.WriteLine("\n" + CommonOptions.MostlyForeign(share, s.Budget.Files, L));
            return 3;
        }

        // ⚠ 讀不進來的 XAML 太多：剩下那幾個量得出來不代表這個答案講得了這個專案（理由見 MostlyUnparsed）
        if (CommonOptions.MostlyUnparsed(s.Budget.Files, prepared.ParseErrorsBeforeOnly, opts.MinCoverage, L) is { } unparsed)
        {
            Console.Error.WriteLine("\n" + unparsed);
            return 3;
        }

        // ⚠ 讀不進來的字串表：那個語言（或來源字串）整批沒檢查，跟 XAML 剖析失敗是同一件事。
        //   排在「沒有位置」前面：使用者該先知道的是「有檔案沒讀到」，不是由它引起的下游症狀。
        if (unreadableTables > 0)
        {
            Console.Error.WriteLine("\n" + Pipeline.UnreadableStringTablesReason(unreadableTables, L));
            return 3;
        }

        if (s.Budget.LocalizableSites == 0)
        { Console.Error.WriteLine("\n" + L.Note("no localizable text sites found — result is not trustworthy")); return 3; }

        // ⚠ 閘門看的是 Resolution 不是 Coverage。Coverage 的分母含「查不到上界」的位置，
        //   那是靜態分析的天花板 —— 拿它當閘門會對每個專案開火，而永遠開火的閘門會被關掉。
        if (s.Budget.Resolution < opts.MinCoverage)
        {
            Console.Error.WriteLine(
                "\n" + L.Note($"resolution {s.Budget.Resolution:F1}% is below --min-coverage {opts.MinCoverage:F0}% — result is not trustworthy"));
            return 3;
        }

        // ⚠ 量到 0 筆就回 exit 0，等於在什麼都沒看的情況下說「沒問題」。
        //   這條原本把 --pseudo 排除在外，而 --pseudo 剛好是最容易量到 0 的模式
        //   （資源引用取不到來源字串時）—— 那個排除本身就是一個謊報健康的洞。
        if (s.Measurements == 0)
        {
            Console.Error.WriteLine("\n" + L.Note(opts.Pseudo
                ? "nothing was measured — --pseudo needs source strings: either literal text in the " +
                  "XAML, or --resx pointing at the neutral-culture .resx the keys come from"
                : "nothing was measured — result is not trustworthy"));
            return 3;
        }

        // 有譯文的語言，卻一筆譯文都沒量到：鍵對不上，或那些字串都不在量得到的位置上
        if (!opts.Pseudo && s.Cultures.Count > 0 && s.TranslatedMeasurements == 0)
        {
            Console.Error.WriteLine(
                "\n" + L.Note("no translated string was actually measured — check --resx and that the keys match " +
                "the ones the XAML refers to"));
            return 3;
        }

        // 某個語言整批沒有判定（阿拉伯文、泰文…，或度量檔沒有那個文字的字型）：
        // 「沒檢查」不能長得跟「通過」一樣
        var skipped = s.PerCulture.Where(p => p.Measured == 0 && p.Unreliable > 0).Select(p => p.Culture).ToList();
        if (skipped.Count > 0)
        {
            Console.Error.WriteLine(
                "\n" + L.Note($"not one string could be measured reliably for: {CheckDiagnostics.ConsoleSafe(string.Join(", ", skipped))} — " +
                "result is not trustworthy for those cultures (export a font that covers the script, " +
                "or leave them out with --culture)"));
            return 3;
        }

        // 記 baseline 的那一次：發現就是要被記下來的東西，不是失敗
        if (opts.WriteBaselinePath is not null) return 0;

        // --pseudo 永遠不擋 build（模式那一行就是這樣說的）。以前 --fail-on warn 讓它 exit 1（2026-12-24 稽核）。
        if (opts.Pseudo)
        {
            if (opts.FailOn == "warn" && reported.Any(f => f.Severity >= FitSeverity.Warn))
                Console.Error.WriteLine("\n" + L.Note("--fail-on has no effect with --pseudo: it reports risk, never fails the build"));
            return 0;
        }

        var blocking = reported.Count(f => f.Severity >= gate);
        if (blocking > 0)
        {
            Console.Error.WriteLine("\n" + L.Note($"{blocking} finding(s) at or above '{opts.FailOn}'"));
            return 1;
        }

        return 0;
    }
}
