using XamlFit.Core.Analysis;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;
using XamlFit.Core.Report;
using XamlFit.Core.Xaml;

namespace XamlFit.Cli;

/// <summary>budget 與 check 共用的前半段：載入度量、套用宣告的內距、掃描。</summary>
internal sealed record Prepared(ChromeTable Chrome, FontResolver Fonts, XamlScanner Scanner, ScanResult Scan)
{
    /// <summary>剖析失敗的 XAML 檔數，<c>--only</c> 縮小報告之前的（<see cref="CommonOptions.MostlyUnparsed"/> 用）。</summary>
    public int ParseErrorsBeforeOnly { get; init; }

    /// <summary>
    /// 不是 WPF 的 XAML 檔數，<c>--only</c> 縮小報告之前的。「幾乎都不是 WPF」那道門（exit 3）用這個，不用摘要裡的。
    /// </summary>
    /// <remarks>
    /// ⚠ 2026-12-26 攻擊面分析 F301：<see cref="ScanResult.Only"/> 縮 ForeignFiles、不縮 FilesScanned，
    ///   而 <c>BudgetSummary.AnalysedShare</c> 拿縮過的非 WPF 數去減沒縮的總檔數 —— <c>--only</c> 點名一個 WPF 檔，
    ///   95% 都是 Avalonia 的專案就算出 100%，這道門不開火。分子分母要來自同一批檔：跟剖析失敗那道門
    ///   （<see cref="ParseErrorsBeforeOnly"/>）一樣看整個專案（維護者 2026-12-26 定的）。摘要裡的 AnalysedShare 照舊給報告顯示。
    /// </remarks>
    public int ForeignFilesBeforeOnly { get; init; }

    /// <summary>看得懂的方言佔全部 XAML 檔的百分比，整個專案算（<c>--only</c> 之前）。</summary>
    public double AnalysedShareBeforeOnly(int files) =>
        files == 0 ? 0 : 100.0 * (files - ForeignFilesBeforeOnly) / files;
}

internal static class Pipeline
{
    /// <summary>
    /// Avalonia 的文字寬度進位到哪些縮放比例的裝置像素（取最寬的）。只放 100%：AvaloniaOracle 只在那裡比對過。
    /// ⚠ 不要把 125%～200% 加回來「保守一點」：Avalonia 在那些比例下連上界（Width、欄寬）也一起捨入到裝置像素，
    ///   只進位文字、不捨入上界，就會在原文剛好放得下的地方報溢出 —— 語料實跑：avsamples 的
    ///   <c>TextBlock Width="70" Text="Rectangle:"</c> 在 100% 是 70 對 70，125% 是 88 對 88 裝置像素，
    ///   都放得下，進位到 125% 卻報需要 70.4。兩邊都捨入之後只剩不到一個裝置像素的差，
    ///   跟 WPF 那邊的 UseLayoutRounding 差距同一類（坑 77），工具不報。
    /// </summary>
    private static readonly IReadOnlyList<double> AvaloniaRoundingScales = [1.0];

    /// <summary>
    /// WinUI 的文字寬度進位到哪些縮放比例的裝置像素。理由跟 <see cref="AvaloniaRoundingScales"/> 一樣：
    /// WinUI 預設 UseLayoutRounding 開著（WinUiOracle --env），上界也一起捨入，只進位 100%。
    /// </summary>
    private static readonly IReadOnlyList<double> WinUiRoundingScales = [1.0];

    /// <summary>
    /// WinUI 3 預設主題的字型與字級（<c>ContentControlThemeFontFamily</c>、<c>ControlContentThemeFontSize</c>，
    /// WinUiOracle --env 量到的）。⚠ 不跟著 Windows 的語言走：拉丁字母以外的字由 DirectWrite 的系統後備畫，
    /// 那一段沒量過，所以解析器不做自動後備（<see cref="FontResolver.ForWinUi"/>）—— 畫不出來的字就是量不到。
    /// </summary>
    public const string WinUiFont = "Segoe UI";
    public const double WinUiFontSize = 14;

    /// <param name="sharing">budget：整排（給譯者的預算要讓後面的按鈕也留在畫面裡）；
    /// check：WPF 實際的順序（要報的是哪一個真的被裁）。</param>
    public static Prepared? Prepare(CommonOptions opts, out int exitCode, RowSharing sharing = RowSharing.WholeRow)
    {
        exitCode = 0;

        var fonts = CommonOptions.LoadFonts(opts, out var fontError);
        if (fontError is not null)
        {
            Console.Error.WriteLine(fontError);   // LoadFonts 已經逃掉了路徑與例外訊息（兩個都可能來自 PR）
            exitCode = 2;
            return null;
        }

        var chrome = ChromeTable.Builtin();
        if (opts.Chrome.Count > 0) chrome = chrome.WithOverrides(opts.Chrome);

        opts.ResolveSourceFont();

        // Avalonia：宣告了字型才分析。一套主題一趟（各自的內距表與預設字級：FluentTheme 14、SimpleTheme 12、SemiTheme 14），
        // 字型解析器共用（內嵌 Inter、進位到像素）。每個檔照它的 App.axaml 套的主題給其中一趟量
        XamlScanner? avalonia = null;
        List<XamlScanner> avaloniaThemes = [];
        if (opts.AvaloniaFont is { } avaloniaFont)
        {
            var avaloniaFonts = fonts.ForAvalonia(MetricsFile.AvaloniaInter().ToMetrics(), AvaloniaRoundingScales);
            XamlScanner Pass(ChromeTable table, string theme, double size, string? blocked) =>
                new(table.ForRewrittenAvalonia(), new ScanOptions
                {
                    NativeDialect = "Avalonia",
                    AvaloniaTheme = theme,
                    AvaloniaThemeBlocked = blocked,
                    DefaultFontFamily = avaloniaFont,
                    DefaultFontSize = size,
                    ExcludeGlobs = opts.Exclude,
                    DefaultFontPinned = true,
                    ElementLanguage = opts.SourceElementLanguage,
                    Sharing = sharing,
                    AssumeWindowMinWidth = opts.AssumeWindowMinWidth,
                }, avaloniaFonts);

            avalonia = Pass(ChromeTable.AvaloniaFluent(), AvaloniaProject.FluentTheme, 14, null);
            avaloniaThemes.Add(Pass(ChromeTable.AvaloniaSimple(), AvaloniaProject.SimpleTheme, 12, null));
            // ⚠ SemiTheme 自己指定一串字型（Inter 排第一，App 沒註冊 Inter 就落到後面的系統字型）：只在宣告的是 Inter 時量
            avaloniaThemes.Add(Pass(ChromeTable.AvaloniaSemi(), AvaloniaProject.SemiTheme, 14,
                avaloniaFont.Equals("Inter", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : $"SemiTheme draws with its own font list, measured only when avalonia.defaultFontFamily is Inter (declared: {avaloniaFont})"));
        }

        // WinUI 3：預設就分析（預設字型是系統主題給的，不必宣告）。自己的內距表（WinUiOracle 量的）、Segoe UI 14、進位到像素
        var winUi = new XamlScanner(ChromeTable.WinUi(), new ScanOptions
        {
            NativeDialect = XamlScanner.WinUi3Dialect,
            DefaultFontFamily = WinUiFont,
            DefaultFontSize = WinUiFontSize,
            ExcludeGlobs = opts.Exclude,
            DefaultFontPinned = true,
            ElementLanguage = opts.SourceElementLanguage,
            Sharing = sharing,
        }, fonts.ForWinUi(WinUiRoundingScales));

        // UWP：預設就分析（跟 WinUI 3 一樣，預設字型是系統主題給的 Segoe UI 14）。樣式有三套，各一趟、各自的內距表（UwpOracle 量的）
        XamlScanner UwpPass(ChromeTable table, string dialect) => new(table, new ScanOptions
        {
            NativeDialect = dialect,
            DefaultFontFamily = WinUiFont,
            DefaultFontSize = WinUiFontSize,
            ExcludeGlobs = opts.Exclude,
            DefaultFontPinned = true,
            ElementLanguage = opts.SourceElementLanguage,
            Sharing = sharing,
        }, fonts.ForWinUi(WinUiRoundingScales));
        List<XamlScanner> uwp =
        [
            UwpPass(ChromeTable.UwpSystem(), XamlScanner.UwpSystemDialect),
            UwpPass(ChromeTable.UwpWinUi27(), XamlScanner.UwpWinUi27Dialect),
            UwpPass(ChromeTable.UwpWinUi28(), XamlScanner.UwpWinUi28Dialect),
        ];

        var scanner = new XamlScanner(chrome, new ScanOptions
        {
            DefaultFontFamily = opts.DefaultFont,
            DefaultFontSize = opts.DefaultSize,
            ExcludeGlobs = opts.Exclude,
            TrustDefaultChrome = opts.AssumeDefaultTheme,
            TreatAs = opts.TreatAs,
            GridPanels = opts.GridPanels,
            ControlWidths = opts.ControlWidths,
            HiddenScrollBars = opts.HiddenScrollBars,
            DisplayScales = opts.DisplayScales ?? ScanOptions.AllDisplayScales,
            DefaultFontPinned = opts.DefaultFontPinned,
            ElementLanguage = opts.SourceElementLanguage,
            Sharing = sharing,
            AssumeWindowMinWidth = opts.AssumeWindowMinWidth,
            PopupMaxWidth = opts.PopupMaxWidth,
            WindowTitleBarWindows11 = opts.WindowTitleBarWindows11,
            VisibilityConverters = opts.VisibilityConverters,
        }, fonts)
        {
            Avalonia = avalonia,
            AvaloniaThemes = avaloniaThemes,
            WinUi = winUi,
            Uwp = uwp,
        };

        var scan = scanner.Scan(opts.Root!);
        var parseErrorsBeforeOnly = scan.ParseErrors;
        var foreignFilesBeforeOnly = scan.ForeignFiles.Count;

        // --only：全專案掃完之後才篩，不是只掃那幾個檔 —— 樣式、字型、字串表與兄弟元素的
        // 寬度都在別的檔案裡，只掃一個檔會量錯（而且是靜默量錯，比沒有這個旗標糟）。
        if (opts.Only.Count > 0)
        {
            var kept = scan.Only(opts.Only, opts.Root!, out var unmatched);
            if (unmatched.Count > 0)
            {
                // 對不到任何檔是**輸入錯誤**，不是「那就都不報」：路徑打錯會得到 0 個文字位置，
                // 而那在這支工具是 exit 3（結果不可信）—— 看起來像專案沒有文字，而不是旗標打錯了
                Console.Error.WriteLine($"--only matched no XAML file under {CheckDiagnostics.ConsoleSafe(opts.Root!)}: " +
                                        CheckDiagnostics.ConsoleSafe(string.Join(", ", unmatched.Select(u => $"'{u}'"))));
                exitCode = 2;
                return null;
            }
            scan = kept;
            // ⚠ 這一行是必要的，不是裝飾：摘要的 files 寫的是**掃過**幾個檔（照舊是全專案），
            //   而 findings 只來自 --only 的那幾個。兩個數字擺在一起會看起來自相矛盾，
            //   不說的話使用者會以為「2 個檔都報過了」。--exclude 不需要這行：它讓 files 自己就少。
            Console.Error.WriteLine(opts.Lang.Note($"only: {CheckDiagnostics.ConsoleSafe(string.Join(", ", opts.Only))} " +
                                    "(the whole project is still scanned for styles, fonts and strings; " +
                                    "summary.files counts what was scanned)"));
        }

        return new Prepared(chrome, fonts, scanner, scan)
        {
            ParseErrorsBeforeOnly = parseErrorsBeforeOnly,
            ForeignFilesBeforeOnly = foreignFilesBeforeOnly,
        };
    }

    /// <summary>
    /// 重掃的結果再套一次 <c>--only</c>。
    /// </summary>
    /// <remarks>
    /// ⚠ 2026-12-26 攻擊面分析 F303：<see cref="XamlScanner.Rescan"/> 從全專案重建結果，而 <c>--only</c> 只在
    ///   <see cref="Prepare"/> 套過一次 —— 同一排有資源字串的兄弟、<c>elementLanguage: "culture"</c>、某個語言的預設字型不同時，
    ///   check 與 budget 會重掃，然後把 <c>--only</c> 以外的位置與 finding 一起報出來（check 還可能因此 exit 1）。
    ///   每一次重掃都要經過這裡。對得到的檔跟第一次一樣（同一批檔），所以不再檢查 unmatched。
    ///   「幾乎都不是 WPF」與剖析失敗那兩道門看的是 <see cref="Prepared.ForeignFilesBeforeOnly"/>／<see cref="Prepared.ParseErrorsBeforeOnly"/>，
    ///   不受這裡縮小影響。
    /// </remarks>
    public static ScanResult Narrowed(ScanResult rescanned, CommonOptions opts) =>
        opts.Only.Count > 0 ? rescanned.Only(opts.Only, opts.Root!, out _) : rescanned;


    /// <summary>把一個語言的字串疊在來源語言上面：那個語言沒翻的鍵，執行期顯示的就是來源語言的字。</summary>
    public static Dictionary<string, string> Overlay(
        IReadOnlyDictionary<string, string>? source, IReadOnlyDictionary<string, string>? culture)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (source is not null) foreach (var (k, v) in source) result[k] = v;
        if (culture is not null) foreach (var (k, v) in culture) result[k] = v;
        return result;
    }

    /// <summary>
    /// 「工具沒看到什麼」的清單。每一條都是結果的一部分 —— 少講一條，
    /// 使用者就會把「沒分析」讀成「沒問題」。走 stderr，不混進可以被解析的 stdout。
    /// </summary>
    public static void PrintBlindSpots(ScanResult scan, BudgetSummary s, Lang? lang = null)
    {
        // 預設英文：既有的呼叫端一個字都不必改。
        var L = lang ?? Lang.En;
        // ⚠ 解析失敗的檔案一定要講。一個壞掉的 XAML 靜默消失 = 謊報健康
        //   （示範專案的註解裡放了連續兩個減號，整份解析失敗，而 check 模式一聲不吭）。
        if (scan.ParseErrors > 0)
        {
            Console.Error.WriteLine(L.Note($"  !! {scan.ParseErrors} file(s) failed to parse and were not analysed:"));
            foreach (var f in scan.ParseErrorFiles.Take(5)) Console.Error.WriteLine($"       {CheckDiagnostics.ConsoleSafe(f)}");
            if (scan.ParseErrorFiles.Count > 5) Console.Error.WriteLine(L.Note($"       … and {scan.ParseErrorFiles.Count - 5} more"));
        }

        if (scan.LayoutRoundingFiles.Count > 0)
            Console.WriteLine(
                L.Note($"  layout rounding  {scan.LayoutRoundingFiles.Count} file(s) set UseLayoutRounding: WPF rounds every size to whole " +
                "device pixels, and text sized to its content can lose about one pixel at its right edge. XamlFit measures without rounding."));

        if (scan.ForeignFiles.Count > 0)
        {
            var byDialect = string.Join(", ", scan.ForeignFiles
                .GroupBy(f => f.Dialect)
                .OrderByDescending(g => g.Count())
                .Select(g => $"{CheckDiagnostics.ConsoleSafe(g.Key)}: {g.Count()}"));
            Console.Error.WriteLine(
                L.Note($"  !! {scan.ForeignFiles.Count} file(s) are not WPF XAML ({byDialect}) and were NOT analysed. " +
                "XamlFit's chrome table, default font and layout rules are WPF's."));
            if (scan.ForeignFiles.Any(f => f.Dialect == "Avalonia"))
                Console.Error.WriteLine(
                    L.Note("     Avalonia files are analysed once you name the font the App draws text with: " +
                    "set avalonia.defaultFontFamily in xamlfit.config.json (for example Inter)."));
            if (scan.ForeignFiles.Any(f => f.Dialect == XamlScanner.WinUiDialect || f.Dialect.StartsWith("UWP", StringComparison.Ordinal)))
                Console.Error.WriteLine(
                    L.Note("     WinUI files are analysed when their project file references Microsoft.WindowsAppSDK or sets UseWinUI (WinUI 3), " +
                    "or makes them UWP with the system styles or WinUI 2.7 or 2.8. " +
                    "Other WinUI 2 versions, Uno and files with no project file above them are not: their default styles were never measured."));
        }

        foreach (var theme in scan.ExternalThemes.Where(t => t.Profile is not null).DistinctBy(t => (t.Profile, t.Scope)))
        {
            Console.Error.WriteLine(
                L.Note($"  external theme '{CheckDiagnostics.ConsoleSafe(theme.Theme)}' (merged in {CheckDiagnostics.ConsoleSafe(theme.DeclaredIn)}): " +
                $"using the chrome, fonts and casing measured for {theme.Profile}."));
        }
        var unmeasured = scan.ExternalThemes.Where(t => t.Profile is null).DistinctBy(t => (t.Theme, t.Scope)).ToList();
        foreach (var theme in unmeasured)
        {
            // ⚠ Scope 是掃描到的檔名或資料夾名（PR 取得到名字）：跟同一行的 Theme、DeclaredIn 一樣逃掉（2026-12-25 稽核 F1）
            var safeScope = CheckDiagnostics.ConsoleSafe(theme.Scope);
            var scope = theme.Scope.Length == 0 ? L.Note("every scanned file")
                : theme.Scope.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ? safeScope
                : L.Note($"files under {safeScope}");
            var note = theme.ProfileNote is { } n && n != "not measured" ? $" ({CheckDiagnostics.ConsoleSafe(n)})" : "";
            Console.Error.WriteLine(
                L.Note($"  !! external theme '{CheckDiagnostics.ConsoleSafe(theme.Theme)}' (merged in {CheckDiagnostics.ConsoleSafe(theme.DeclaredIn)}) restyles standard controls in {scope}{note}."));
        }
        if (unmeasured.Count > 0)
            Console.Error.WriteLine(
                L.Note("     Their chrome is defined outside this project, so text inside them is reported as blocked.\n" +
                "     Declare the real chrome under \"chrome\" in xamlfit.config.json, or pass --assume-default-theme\n" +
                "     if the theme does not change control padding."));

        if (s.MissingFonts.Count > 0)
            Console.Error.WriteLine(
                L.Note($"  !! no font metrics for: {string.Join(", ", s.MissingFonts.Select(CheckDiagnostics.ConsoleSafe))}  " +
                "(run 'xamlfit fonts export --family \"<name>\"', or list the family under \"absentFonts\" if target machines do not have it)"));

        if (s.InvalidIgnores > 0)
            Console.Error.WriteLine(
                L.Note($"  !! {s.InvalidIgnores} xamlfit-ignore comment(s) have no reason, or a commented-out element or text after them, and were NOT applied"));
    }

    /// <summary>
    /// 讀不進來的字串表（.resx 與 .resw）—— 跟 XAML 的剖析失敗是同一件事，一定要講。
    /// ⚠ 2026-12-24 稽核之前它們被默默丟掉：Strings.de.resx 多一行 DOCTYPE，德文整批從檢查裡消失，exit 0。
    /// </summary>
    public static void PrintUnreadableStringTables(IReadOnlyList<UnreadableStringTable> tables, Lang? lang = null)
    {
        var L = lang ?? Lang.En;
        if (tables.Count == 0) return;
        Console.Error.WriteLine(L.Note($"  !! {tables.Count} string table(s) (.resx/.resw) failed to parse and were not read:"));
        foreach (var t in tables.Take(5)) Console.Error.WriteLine($"       {CheckDiagnostics.ConsoleSafe(t.File)}");
        if (tables.Count > 5) Console.Error.WriteLine(L.Note($"       … and {tables.Count - 5} more"));
    }

    /// <summary>
    /// 讀不進來的字串表裡，會改變這一次答案的那些（要拿它擋成不可信的）。
    /// 來源語言的一定算（資源字串「目前有多寬」與 --pseudo 都靠它）；譯文只在這一次真的要檢查那個語言時才算
    /// （--source-only／--pseudo 不看譯文、--culture 只看點名的那幾個）。
    /// </summary>
    public static List<UnreadableStringTable> UnreadableThatMatter(
        IEnumerable<UnreadableStringTable> tables, CommonOptions opts, bool translationsMatter) =>
        [.. tables.Where(t => t.Culture == ResxReader.NeutralCulture
            || (translationsMatter && !opts.SourceOnly && !opts.Pseudo
                && (opts.Cultures.Count == 0 || opts.Cultures.Contains(t.Culture, StringComparer.OrdinalIgnoreCase))))];

    /// <summary>
    /// 讀 --resx 的資料夾。讀不進來的檔加進 <paramref name="unreadable"/>，路徑換成掃描根相對（掃描根外面的照原樣、完整路徑），
    /// 跟 .resw 與 XAML 的位置同一種寫法。回傳讀到的表。
    /// </summary>
    public static IReadOnlyList<CultureStrings> ReadResx(string dir, string root, List<UnreadableStringTable> unreadable)
    {
        var broken = new List<UnreadableStringTable>();
        var found = ResxReader.ReadDirectory(dir, broken);
        unreadable.AddRange(broken.Select(t => t with { File = RootRelative(t.File, root) }));
        return found;
    }

    private static string RootRelative(string file, string root)
    {
        try
        {
            var full = Path.GetFullPath(file);
            var rel = Path.GetRelativePath(Path.GetFullPath(root), full);
            return (rel.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(rel) ? full : rel).Replace('\\', '/');
        }
        catch (Exception) { return file.Replace('\\', '/'); }
    }

    /// <summary>check 與 budget 共用同一句話。⚠ 字面值要留在 <c>L.Note(…)</c> 裡面：漏翻測試掃的是原始碼裡的呼叫。</summary>
    public static string UnreadableStringTablesReason(int count, Lang L) =>
        L.Note($"{count} string table(s) (.resx/.resw) could not be parsed, so the strings in them were not checked — result is not trustworthy");

    public static void PrintBlockedReasons(BudgetSummary s, int take = 10, Lang? lang = null)
    {
        var L = lang ?? Lang.En;
        if (s.BlockedReasons.Count == 0) return;

        Console.WriteLine();
        Console.WriteLine(L.Note("why sites are blocked:"));
        foreach (var (reason, n) in s.BlockedReasons.Take(take))
            Console.WriteLine($"  {n,6}  {CheckDiagnostics.ConsoleSafe(reason)}");
        if (s.BlockedReasons.Count > take)
            Console.WriteLine($"  {s.BlockedReasons.Skip(take).Sum(r => r.Count),6}" + L.Note("  (other reasons — see --json)"));

        if (s.UndeclaredChrome.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine(L.Note("controls whose chrome is not known (declare under \"chrome\" in xamlfit.config.json to unblock):"));
            foreach (var (element, n) in s.UndeclaredChrome.Take(8))
                Console.WriteLine($"  {n,6}  {CheckDiagnostics.ConsoleSafe(element)}");
        }
    }

    /// <summary>
    /// 寫輸出檔。寫不進去是輸入／環境錯誤（exit 2），不是當掉 ——
    /// 第一版讓例外直接飛出去，CI 上看到的是一串堆疊追蹤而不是「這個路徑寫不進去」。
    /// </summary>
    public static bool TryWrite(string path, string content)
    {
        try
        {
            // ⚠ 不替使用者建立目錄。路徑打錯（或被 shell 解讀成別的地方）時，
            //   默默在別處建出一棵目錄樹比直接說「那個目錄不存在」糟得多 ——
            //   實測在 Git Bash 下 /tmp/x/out.json 會被當成目前磁碟根目錄底下的 tmp/x。
            // ⚠ 寫之前先問路徑上有沒有符號連結（2026-12-25 稽核 F21）：`--sarif fit.sarif` 寫在 checkout 裡，
            //   PR 可以把 fit.sarif 換成指向 runner 上任何檔案的連結（File.WriteAllText 跟著連結走，懸空的連結還會把目標建出來），
            //   之後的步驟執行那個檔就是執行報告的內容。Action 寫在 $RUNNER_TEMP，PR 碰不到，不受影響。
            if (XamlFit.Core.PathLinks.FirstLink(path) is { } link)
            {
                Console.Error.WriteLine($"cannot write {CheckDiagnostics.ConsoleSafe(path)}: {CheckDiagnostics.ConsoleSafe(link)} is a symbolic link — " +
                                        "refusing to write through it (a link in the checkout can point anywhere); write the report somewhere else");
                return false;
            }
            File.WriteAllText(path, content);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or ArgumentException or System.Security.SecurityException)
        {
            Console.Error.WriteLine($"cannot write {CheckDiagnostics.ConsoleSafe(path)}: {CheckDiagnostics.ConsoleSafe(ex.Message)}");
            return false;
        }
    }

    public static string Trunc(string s, int n)
    {
        s = CheckDiagnostics.ConsoleSafe(s);
        return s.Length <= n ? s : s[..(n - 1)] + "…";
    }

    /// <summary>
    /// 截斷並補空白到固定的**終端機欄寬**。中日韓全形字佔兩欄 —— 用字元數補，
    /// 實際用在 Kindling 時表格的檔名欄整個歪掉。
    /// </summary>
    public static string Column(string s, int cells)
    {
        s = CheckDiagnostics.ConsoleSafe(s);
        var total = 0;
        foreach (var rune in s.EnumerateRunes()) total += CellWidth(rune.Value);

        var sb = new System.Text.StringBuilder();
        var used = 0;
        if (total <= cells)
        {
            sb.Append(s);
            used = total;
        }
        else
        {
            foreach (var rune in s.EnumerateRunes())
            {
                var w = CellWidth(rune.Value);
                if (used + w > cells - 1) break;   // 留一欄給刪節號
                sb.Append(rune.ToString());
                used += w;
            }
            sb.Append('…');
            used++;
        }
        return sb.Append(' ', Math.Max(0, cells - used)).ToString();
    }

    /// <summary>終端機欄寬：東亞全形與寬字元 2 欄，組合用字元與零寬字元 0 欄，其餘 1 欄。</summary>
    internal static int CellWidth(int cp) =>
        XamlFit.Core.Fonts.TextMeasure.IsDefaultIgnorable(cp)
        || System.Globalization.CharUnicodeInfo.GetUnicodeCategory(cp) is System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.EnclosingMark ? 0
        : cp is (>= 0x1100 and <= 0x115F) or (>= 0x2E80 and <= 0x303E) or (>= 0x3041 and <= 0x33FF)
            or (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xA000 and <= 0xA4CF)
            or (>= 0xAC00 and <= 0xD7A3) or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE4F)
            or (>= 0xFF00 and <= 0xFF60) or (>= 0xFFE0 and <= 0xFFE6) or (>= 0x1F300 and <= 0x1F64F)
            or (>= 0x1F900 and <= 0x1F9FF) or (>= 0x20000 and <= 0x3FFFD) ? 2
        : 1;
}
