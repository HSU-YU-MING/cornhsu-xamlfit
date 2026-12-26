using System.Globalization;
using XamlFit.Core.Analysis;
using XamlFit.Core.Fonts;
using XamlFit.Core.Report;

namespace XamlFit.Cli;

/// <summary>budget 與 check 共用的旗標。</summary>
internal sealed class CommonOptions
{
    public string? Root { get; set; }
    public string? CsvPath { get; set; }
    public string? JsonPath { get; set; }
    public string? SitesPath { get; set; }
    public string? MetricsPath { get; set; }

    /// <summary>畫面資料檔，可重複。<c>screen</c> 命令專用。</summary>
    public List<string> ScreenPaths { get; } = [];

    /// <summary>獨立供應的期望指紋。對不上就是不可信（exit 3）。</summary>
    public string? ExpectFingerprintPath { get; set; }

    /// <summary>版控裡的情境清單 —— 政策的唯一來源（見 ScenarioPolicy）。</summary>
    public string? ExpectationsPath { get; set; }

    /// <summary>重算與匯出端對帳的容差（DIP）。</summary>
    public double TolerancePx { get; set; } = XamlFit.Core.Measured.TextFitAudit.DefaultTolerancePx;
    public string DefaultFont { get; set; } = "Segoe UI";
    public double DefaultSize { get; set; } = 12;
    /// <summary>⚠ budget 是匯出不是閘門，預設 0（只報告）；check 是閘門，預設 60。
    /// 永遠開火的閘門會被關掉。</summary>
    public double MinCoverage { get; set; } = 0;

    /// <summary>
    /// 看得懂的方言（WPF）至少要佔全部 XAML 檔這麼多（%），不然 exit 3。
    ///
    /// ⚠ 這不是 <see cref="MinCoverage"/>，兩者擋的是不同的事：MinCoverage 問
    ///   「掃到的東西裡算得出來的有多少」，這個問「掃到的東西佔專案的多少」。
    ///   不是 WPF 的檔不進 Resolution 的分子也不進分母，所以 MinCoverage 對它完全是瞎的。
    ///
    /// ⚠ 這個值不給旗標調。它要擋的是「幾乎整個專案都是別的框架」這種拿錯工具的情形，
    ///   那不是專案調一個數字就該放行的事；真的只想看 WPF 那一小塊，用 --exclude
    ///   或直接把路徑指到那個子目錄 —— 那樣分母就跟著縮小，這道門自然不會開火。
    ///   10 這個數字是實查選的，理由寫在 BudgetCommand 的閘門那一段。
    /// </summary>
    public const double MinAnalysedShare = 10;

    /// <summary>兩個入口（budget／check）共用同一句話，不然同一件事會有兩種講法。</summary>
    /// <remarks>⚠ 句子要寫在 <c>L.Note(…)</c> 裡面：ChineseTests 只查得到字面值在 Note 呼叫裡的句子。
    /// 以前呼叫端是 <c>L.Note(MostlyForeign(…))</c>，傳進去的是組好的字串，表裡也沒有這一句 —— <c>--lang zh-Hant</c> 照印英文（2026-12-24 稽核）。</remarks>
    public static string MostlyForeign(double share, int files, Lang L) =>
        L.Note(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"only {share:F1}% of the {files} XAML file(s) is WPF — result is not trustworthy"));

    /// <summary>
    /// 讀不進來的 XAML 太多 → 不可信（exit 3）。剖析成功的檔佔全部 XAML 檔不到 <paramref name="minCoverage"/>%
    /// 時回那一句話，否則 null。
    ///
    /// ⚠ 跟 <see cref="MinAnalysedShare"/> 同一種盲點：讀不進來的檔一個文字位置都沒有，
    ///   所以它們對 Resolution 的分子跟分母**都是零**。2026-12-24 稽核實跑：1 個正常的檔加 20 個
    ///   讀不進來的，<c>resolution 100%</c>、exit 0 —— 只是把那 20 個檔列在 stderr 而已。
    /// ⚠ 門檻與說法照 XamlKeys 的同一道門（<c>Analyzer.ReferencesUnparsed</c>）：用的是**這一次的**
    ///   <c>--min-coverage</c>（check 預設 60、budget 預設 0 也就是不擋），不是另外一個常數。
    ///   四支站在同一個位子：XamlContrast 也照這個加。
    /// ⚠ 分母是掃到的全部 XAML（含別的方言），分子扣掉剖析失敗的 —— 用 <c>--only</c> 之前的數字
    ///   （<see cref="Prepared.ParseErrorsBeforeOnly"/>）：報告縮小不會讓壞掉的檔變少。
    /// </summary>
    public static string? MostlyUnparsed(int files, int parseErrors, double minCoverage, Lang L)
    {
        if (files == 0 || parseErrors == 0 || 100.0 * (files - parseErrors) / files >= minCoverage) return null;
        return L.Note(string.Create(CultureInfo.InvariantCulture,
            $"{parseErrors} of {files} XAML file(s) could not be parsed (minimum {minCoverage:F0}% must parse) — text inside them was not measured — result is not trustworthy"));
    }

    public double MarginPercent { get; set; } = 5;
    public List<string> ResxDirs { get; } = [];
    public List<string> Cultures { get; } = [];
    public List<string> Exclude { get; } = [];

    /// <summary>--only：只報這些檔案或資料夾底下的問題（專案內相對路徑）。空 = 全部。
    /// ⚠ 全專案照舊掃完 —— 樣式、字型與字串表在別的檔案裡，只掃一個檔會量錯。
    /// 刻意不做成 config 欄位：「這次只看哪裡」是當下的意圖，寫進設定檔會變成一個
    /// 長期生效、而且在報告裡看不出來的縮水。</summary>
    public List<string> Only { get; } = [];
    public List<string> AbsentFonts { get; } = [];
    public Dictionary<string, double> Chrome { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> DefaultFontByCulture { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> TreatAs { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, XamlFit.Core.Xaml.GridPanel> GridPanels { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> ControlWidths { get; } = new(StringComparer.Ordinal);
    public HashSet<string> HiddenScrollBars { get; } = new(StringComparer.Ordinal);
    public List<double>? DisplayScales { get; set; }
    public string? SourceCulture { get; set; }

    /// <summary>沒寫 xml:lang 的元素的語言；"culture" = 跟著正在檢查的語言。</summary>
    public string ElementLanguage { get; set; } = XamlFit.Core.Fonts.FontFallback.DefaultLanguage;

    public bool ElementLanguageFollowsCulture =>
        ElementLanguage.Equals("culture", StringComparison.OrdinalIgnoreCase);

    /// <summary>掃描來源語言時用的元素語言。</summary>
    public string SourceElementLanguage =>
        ElementLanguageFollowsCulture ? SourceCulture ?? XamlFit.Core.Fonts.FontFallback.DefaultLanguage : ElementLanguage;

    /// <summary>專案套了外部佈景也照樣用內建的內距表。</summary>
    public bool AssumeDefaultTheme { get; set; }

    /// <summary>可以縮小的視窗用 MinWidth 當上界（設定檔 assumeWindowMinWidth／--assume-window-min-width）。</summary>
    public bool AssumeWindowMinWidth { get; set; }

    /// <summary>快顯最寬多寬（設定檔 popupMaxWidth／--popup-max-width）。null = 不檢查快顯。</summary>
    public double? PopupMaxWidth { get; set; }

    /// <summary>標題照 Windows 11 實量的標題列檢查（設定檔 windowTitleBar: "windows11"）。</summary>
    public bool WindowTitleBarWindows11 { get; set; }

    /// <summary>Visibility 轉換器的意思（設定檔 visibilityConverters）。</summary>
    public IReadOnlyDictionary<string, bool> VisibilityConverters { get; set; } = new Dictionary<string, bool>();

    /// <summary>Avalonia 的檔用哪支字型量（設定檔 avalonia.defaultFontFamily）。null = Avalonia 的檔不分析。</summary>
    public string? AvaloniaFont { get; set; }

    /// <summary>CSV 不做公式中和。餵進翻譯平台 API、需要逐位元組相同的原文時用。</summary>
    public bool CsvRaw { get; set; }
    public bool Pseudo { get; set; }

    /// <summary>只檢查來源語言自己（寫死的文字、中性語言的資源值），不需要任何譯文。</summary>
    public bool SourceOnly { get; set; }
    public string FailOn { get; set; } = "fail";

    /// <summary>報告的語言（主控台與 Markdown）。JSON／SARIF／MSBuild／CSV 不跟著變，見 <see cref="Lang"/>。</summary>
    public Lang Lang { get; set; } = Lang.En;
    public string? BaselinePath { get; set; }
    public string? WriteBaselinePath { get; set; }
    public string? ConfigPath { get; set; }
    public string? SarifPath { get; set; }

    /// <summary>--md：Markdown 報告（給 PR 留言用）。</summary>
    public string? MdPath { get; set; }
    public bool MsBuild { get; set; }

    /// <summary>旗標有沒有被明寫。⚠ 設定檔只能補旗標**沒給**的值，不能蓋掉旗標 ——
    /// 命令列是當下的意圖，設定檔是預設值。</summary>
    private readonly HashSet<string> _explicitFlags = new(StringComparer.Ordinal);

    public bool WasGiven(string flag) => _explicitFlags.Contains(flag);

    /// <summary>只屬於 budget 的旗標。</summary>
    public static readonly string[] BudgetOnly = ["--csv", "--csv-raw", "--sites"];

    /// <summary>只屬於 check 的旗標。</summary>
    public static readonly string[] CheckOnly = ["--baseline", "--write-baseline", "--pseudo", "--source-only", "--sarif", "--md", "--msbuild", "--fail-on"];

    /// <summary>
    /// 給了別的子指令才有的旗標：回傳錯誤訊息（exit 2）。
    /// ⚠ 第一版兩個子指令共用一份解析，<c>check --sites x.csv</c> 照收不誤、什麼都沒寫 ——
    ///   跟設定檔裡沒作用的鍵是同一種問題：寫了以為有生效。對照腳本因此讀到一份舊的檔案。
    /// </summary>
    public string? ForeignFlag(string command, string[] foreign) =>
        foreign.FirstOrDefault(WasGiven) is { } flag ? $"{flag} is not an option of {command}" : null;

    public string? UnsupportedFlag(string command, params string[] supported) =>
        _explicitFlags.FirstOrDefault(flag => !supported.Contains(flag, StringComparer.Ordinal)) is { } flag
            ? $"{flag} is not an option of {command}" : null;

    public static CommonOptions Parse(string[] args, out string? error)
    {
        var o = new CommonOptions();
        string? err = null;   // out 參數不能被區域函式捕捉，所以先用區域變數

        var endOfOptions = false;   // 「--」之後的都是路徑（GitHub Action 把路徑放在 -- 後面：叫 --version 的資料夾也不會被當成旗標）
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (!endOfOptions && a == "--") { endOfOptions = true; continue; }
            if (endOfOptions)
            {
                if (o.Root is not null) { error = $"unexpected extra argument: {CheckDiagnostics.ConsoleSafe(a)}"; return o; }
                o.Root = a;
                continue;
            }
            if (a.StartsWith("--", StringComparison.Ordinal)) o._explicitFlags.Add(a);

            string? Next(string flag)
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                { err = $"{flag} needs a value"; return null; }
                return args[++i];
            }

            switch (a)
            {
                case "--csv": o.CsvPath = Next(a); break;
                case "--json": o.JsonPath = Next(a); break;
                case "--sites": o.SitesPath = Next(a); break;
                case "--screen": if (Next(a) is { } sc) o.ScreenPaths.Add(sc); break;
                case "--expect-fingerprint": o.ExpectFingerprintPath = Next(a); break;
                case "--expectations": o.ExpectationsPath = Next(a); break;
                case "--tolerance":
                    if (!TryNumber(Next(a), 0, 100, out var tol)) { if (err is null) err = "--tolerance needs a number of DIP between 0 and 100"; break; }
                    o.TolerancePx = tol; break;
                case "--metrics": o.MetricsPath = Next(a); break;
                case "--default-font": o.DefaultFont = Next(a) ?? o.DefaultFont; o._defaultFontPinned = true; break;
                case "--resx": if (Next(a) is { } rd) o.ResxDirs.Add(rd); break;
                case "--culture": if (Next(a) is { } cu) o.Cultures.Add(cu); break;
                case "--baseline": o.BaselinePath = Next(a); break;
                case "--write-baseline": o.WriteBaselinePath = Next(a); break;
                case "--pseudo": o.Pseudo = true; break;
                case "--source-only": o.SourceOnly = true; break;
                case "--csv-raw": o.CsvRaw = true; break;
                case "--config": o.ConfigPath = Next(a); break;
                // 路徑篩選（四件套對齊）。可重複。--exclude 跟 config 的 exclude 取聯集
                case "--exclude":
                    if (Next(a) is not { Length: > 0 } ex) { err ??= "--exclude needs a path fragment"; break; }
                    o.Exclude.Add(ex); break;
                case "--only":
                    if (Next(a) is not { Length: > 0 } on) { err ??= "--only needs a file or folder"; break; }
                    o.Only.Add(on); break;
                case "--sarif": o.SarifPath = Next(a); break;
                case "--md": o.MdPath = Next(a); break;
                case "--msbuild": o.MsBuild = true; break;
                case "--assume-default-theme": o.AssumeDefaultTheme = true; break;
                case "--assume-window-min-width": o.AssumeWindowMinWidth = true; break;
                case "--popup-max-width":
                    if (!double.TryParse(Next(a), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var popupMax)
                        || !double.IsFinite(popupMax) || popupMax < 1 || popupMax > 4000)
                    { err = "--popup-max-width takes a width in DIP between 1 and 4000"; error = err; return o; }
                    o.PopupMaxWidth = popupMax; break;
                case "--source-culture": o.SourceCulture = Next(a); break;

                case "--lang":
                    // 認不得就 exit 2，不要默默退回英文 —— 那會讓使用者以為翻譯沒做。
                    if (Lang.ById(Next(a)) is not { } picked)
                    { err = $"--lang must be one of: {Lang.Ids}"; error = err; return o; }
                    o.Lang = picked; break;

                case "--fail-on":
                    var fo = Next(a);
                    if (fo is not ("fail" or "warn")) { err = "--fail-on takes 'fail' or 'warn'"; error = err; return o; }
                    o.FailOn = fo; break;

                case "--default-size":
                    if (!TryNumber(Next(a), 1, 400, out var ds)) { err = "--default-size takes a number between 1 and 400"; error = err; return o; }
                    o.DefaultSize = ds; break;

                case "--min-coverage":
                    if (!TryNumber(Next(a), 0, 100, out var mc)) { err = "--min-coverage takes a number between 0 and 100"; error = err; return o; }
                    o.MinCoverage = mc; break;

                case "--margin":
                    if (!TryNumber(Next(a), 0, 100, out var mg)) { err = "--margin takes a number between 0 and 100"; error = err; return o; }
                    o.MarginPercent = mg; break;

                default:
                    if (a.StartsWith('-')) { error = $"unknown argument: {CheckDiagnostics.ConsoleSafe(a)}"; return o; }
                    if (o.Root is not null) { error = $"unexpected extra argument: {CheckDiagnostics.ConsoleSafe(a)}"; return o; }

                    o.Root = a;
                    break;
            }

            if (err is not null) { error = err; return o; }
        }

        error = err;
        return o;
    }

    // ⚠ NaN 對任何比較都是 false，範圍檢查擋不住它；IsFinite 一併擋掉 Infinity。
    //   （這條來自 XamlContrast 的 --min-coverage，同一個坑。）
    private static bool TryNumber(string? v, double min, double max, out double value)
    {
        value = 0;
        return v is not null
            && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value)
            && value >= min && value <= max;
    }

    /// <summary>
    /// 套用 <c>xamlfit.config.json</c>。
    ///
    /// ⚠ 只補旗標**沒給**的值。命令列是當下的意圖，設定檔是預設值 ——
    ///   反過來會讓使用者在命令列寫了東西卻沒生效，而且不會有任何提示。
    /// ⚠ 設定檔寫錯要 exit 2 並指出欄位名，不能靜默忽略。
    /// </summary>
    public static int ApplyConfig(CommonOptions o)
    {
        var path = o.ConfigPath;
        if (path is null)
        {
            var beside = Path.Combine(o.Root ?? ".", FitConfig.DefaultFileName);
            // ⚠ 根目錄旁邊的設定檔是 checkout 裡的檔：它是符號連結的話不跟（2026-12-25 稽核 F16）。
            //   先問連結、再問存在 —— File.Exists 會跟著連結走（指向 UNC 就在那一刻連出去；指向 /dev/stdout 讀的時候卡住）。
            if (XamlFit.Core.PathLinks.IsLink(beside))
            {
                Console.Error.WriteLine($"{CheckDiagnostics.ConsoleSafe(beside)} is a symbolic link — refusing to follow it " +
                                        "(a link in the checkout can point outside it); pass --config with the real file");
                return 2;
            }
            if (!File.Exists(beside)) return 0;      // 沒有設定檔是正常的
            path = beside;
        }
        else if (LinkedInput(path, "--config", o.Root) is { } linkedConfig)
        {
            Console.Error.WriteLine(linkedConfig);
            return 2;
        }
        else if (!File.Exists(path))
        {
            Console.Error.WriteLine($"config file not found: {CheckDiagnostics.ConsoleSafe(path)}");
            return 2;
        }

        var (config, problems) = FitConfig.Load(path);
        if (problems.Count > 0)
        {
            // ⚠ 欄位名與 JSON 剖析器的訊息都帶著設定檔裡的字（打錯的屬性名、鍵）：設定檔在 CI 上是 PR 的一部分，
            //   原樣印出去的話一個叫 ##vso[…] 的屬性名就是一行指令（2026-12-24 稽核）
            Console.Error.WriteLine($"{CheckDiagnostics.ConsoleSafe(path)} has {problems.Count} problem(s):");
            foreach (var p in problems) Console.Error.WriteLine($"  {CheckDiagnostics.ConsoleSafe(p.ToString())}");
            return 2;
        }
        if (config is null) return 2;

        Console.Error.WriteLine($"config: {CheckDiagnostics.ConsoleSafe(path)}");

        // ⚠ 設定檔裡的相對路徑是**相對於設定檔**的，不是相對於目前的工作目錄 ——
        //   否則同一份設定檔在本機（從 repo 根跑）與 CI（從別的目錄跑）會指到不同的地方。
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        // ⚠ 組合之後的結果再擋一次網路路徑：設定檔在網路磁碟上時，相對路徑解析出來就是 UNC（2026-12-24 資安審查）
        var networkPaths = new List<string>();
        string Resolve(string p) => FitConfig.ResolvePath(baseDir, p) is { } resolved ? Confined(p, Linked(p, resolved)) : Remember(p);
        string Remember(string p) { networkPaths.Add(p); return p; }
        // ⚠ 字面上是本機路徑，實體可以不是：設定檔寫 "metrics": "fonts/m.json"、PR 把 fonts 換成指向 \\host\share 的連結，
        //   上面那道只看字串的網路路徑檢查就過了（2026-12-25 稽核 F16、F33）。設定檔旁邊（PR 的 checkout）以下的每一層都不准是連結；
        //   設定檔外面的絕對路徑是操作者自己寫的，只看它自己。
        var linkedPaths = new List<(string Given, string Link)>();
        string Linked(string given, string resolved)
        {
            if ((XamlFit.Core.PathLinks.FirstLink(resolved, baseDir) ?? XamlFit.Core.PathLinks.FirstLink(resolved)) is { } link)
                linkedPaths.Add((given, link));
            return resolved;
        }
        // ⚠ Attack-surface gate F101: a config file that lies in a git checkout — found by itself next to the scanned folder,
        //   or named with --config / the Action's config input — is on CI part of the pull request, so its metrics and resx
        //   may not point outside that checkout — otherwise the pull request picks files anywhere on the runner and their
        //   strings land in the log, the reports and the PR comment. What decides is where the file lies, not how it was
        //   named: the pull request can edit a file in the checkout either way (2026-12-26, extended to --config after the
        //   post-commit review). ../ inside the checkout (a shared metrics file one folder up) is unchanged. --metrics and
        //   --resx are the operator's own and still take any local path; so does a config file with no .git above it
        //   (one the workflow wrote to $RUNNER_TEMP, say). The checkout is looked up only when a path from the file is
        //   actually used (no extra file probes otherwise).
        string? checkout = null;
        var checkoutLooked = false;
        var outsidePaths = new List<string>();
        string Confined(string given, string resolved)
        {
            if (!checkoutLooked) { checkout = XamlFit.Core.PathLinks.CheckoutOf(baseDir); checkoutLooked = true; }
            if (checkout is not null && !XamlFit.Core.PathLinks.IsInside(checkout, resolved)) outsidePaths.Add(given);
            return resolved;
        }

        if (!o.WasGiven("--default-font") && config.DefaultFontFamily is { } fam) { o.DefaultFont = fam; o._defaultFontPinned = true; }
        if (!o.WasGiven("--default-size") && config.DefaultFontSize is { } size) o.DefaultSize = size;
        if (!o.WasGiven("--margin") && config.MarginPercent is { } margin) o.MarginPercent = margin;
        if (!o.WasGiven("--min-coverage") && config.MinCoverage is { } cov) o.MinCoverage = cov;
        if (!o.WasGiven("--metrics") && config.Metrics is { } metrics) o.MetricsPath = Resolve(metrics);
        if (!o.WasGiven("--assume-default-theme") && config.AssumeDefaultTheme is { } assume) o.AssumeDefaultTheme = assume;
        if (!o.WasGiven("--assume-window-min-width") && config.AssumeWindowMinWidth is { } minWidth) o.AssumeWindowMinWidth = minWidth;
        if (!o.WasGiven("--popup-max-width") && config.PopupMaxWidth is { } popupMaxWidth) o.PopupMaxWidth = popupMaxWidth;
        if (config.WindowTitleBar == "windows11") o.WindowTitleBarWindows11 = true;
        if (config.VisibilityConverters is { } converters) o.VisibilityConverters = converters;
        if (config.Avalonia?.DefaultFontFamily is { } avaloniaFont) o.AvaloniaFont = avaloniaFont.Trim();

        if (!o.WasGiven("--source-culture") && config.SourceCulture is { } sourceCulture) o.SourceCulture = sourceCulture;
        if (config.ElementLanguage is { } elementLanguage) o.ElementLanguage = elementLanguage;
        if (config.DefaultFontByCulture is { Count: > 0 } byCulture)
            foreach (var (culture, font) in byCulture) o.DefaultFontByCulture[culture] = font;

        if (config.Exclude is { Count: > 0 } excl) o.Exclude.AddRange(excl);
        if (config.AbsentFonts is { Count: > 0 } absent) o.AbsentFonts.AddRange(absent);
        if (config.Chrome is { Count: > 0 } chrome)
            foreach (var (name, value) in chrome) o.Chrome[name] = value;
        if (config.TreatAs is { Count: > 0 } treatAs)
            foreach (var (from, to) in treatAs) o.TreatAs[from] = to;
        if (config.GridPanels is { Count: > 0 } gridPanels)
            foreach (var (name, p) in gridPanels)
                o.GridPanels[name] = new XamlFit.Core.Xaml.GridPanel(p.ColumnCount, p.StarColumns, p.AutoLayoutColumns);
        if (config.HiddenScrollBars is { Count: > 0 } hiddenBars)
            foreach (var name in hiddenBars) o.HiddenScrollBars.Add(name);
        if (config.ControlWidths is { Count: > 0 } controlWidths)
            foreach (var (name, width) in controlWidths) o.ControlWidths[name] = width;
        if (config.DisplayScales is { Count: > 0 } scales) o.DisplayScales = [.. scales.Distinct().Order()];

        // 清單型的：旗標給了就不從設定檔補（不要混成一個難以預測的聯集）
        if (o.ResxDirs.Count == 0 && config.Resx is { Count: > 0 } resx) o.ResxDirs.AddRange(resx.Select(Resolve));
        if (o.Cultures.Count == 0 && config.Cultures is { Count: > 0 } cultures) o.Cultures.AddRange(cultures);

        if (networkPaths.Count > 0)
        {
            foreach (var p in networkPaths)
                Console.Error.WriteLine($"{CheckDiagnostics.ConsoleSafe(path)}: {CheckDiagnostics.ConsoleSafe(p)} resolves to a network (UNC) path — " +
                                       "point it at a local file (the config file's own folder is on a network share)");
            return 2;
        }
        if (linkedPaths.Count > 0)
        {
            foreach (var (given, link) in linkedPaths)
                Console.Error.WriteLine($"{CheckDiagnostics.ConsoleSafe(path)}: {CheckDiagnostics.ConsoleSafe(given)} goes through a symbolic link " +
                                       $"({CheckDiagnostics.ConsoleSafe(link)}) — refusing to follow it (a link in the checkout can point outside it)");
            return 2;
        }
        if (outsidePaths.Count > 0)
        {
            foreach (var p in outsidePaths)
                Console.Error.WriteLine($"{CheckDiagnostics.ConsoleSafe(path)}: {CheckDiagnostics.ConsoleSafe(p)} is outside the checkout " +
                                       $"({CheckDiagnostics.ConsoleSafe(checkout ?? "")}) — a config file in the checkout " +
                                       "(on CI, part of the pull request) may not point outside it; pass --metrics or --resx to use a path outside");
            return 2;
        }
        return 0;
    }

    /// <summary>
    /// 來源語言的預設字型。優先序：<c>--default-font</c>／設定檔明寫的 &gt; 來源語言的系統字型 &gt; Segoe UI。
    /// 要在 <see cref="ApplyConfig"/> 之後呼叫。
    /// </summary>
    public void ResolveSourceFont()
    {
        if (_defaultFontPinned || SourceCulture is null) return;
        if (CultureFonts.DefaultFor(SourceCulture, DefaultFontByCulture) is { } font) DefaultFont = font;
    }

    private bool _defaultFontPinned;

    /// <summary>使用者有沒有明確指定預設字型（旗標或設定檔）。來源語言不算 —— 那只是在說 Windows 是哪個語言。</summary>
    public bool DefaultFontPinned => _defaultFontPinned;

    public static FontResolver LoadFonts(CommonOptions o, out string? error)
    {
        error = null;

        string? path;
        if (o.MetricsPath is not null)
        {
            // 命令列的 --metrics 經過連結就不跟（F202）。設定檔給的那一個在 ApplyConfig 已經查過了（從設定檔的資料夾起每一層）
            if (o.WasGiven("--metrics") && LinkedInput(o.MetricsPath, "--metrics", o.Root) is { } linkedMetrics)
            {
                error = linkedMetrics;
                return new FontResolver([]);
            }
            // ⚠ 明確指定的度量檔不存在是輸入錯誤（exit 2）。第一版會默默退回去找預設檔名，
            //   於是打錯路徑的人拿到的是用**別的**度量檔算出來的結果，而且沒有任何提示。
            if (!File.Exists(o.MetricsPath))
            {
                // 路徑可以來自設定檔（PR 的一部分）：逃掉再印（2026-12-25 稽核 F7）
                error = $"metrics file not found: {CheckDiagnostics.ConsoleSafe(o.MetricsPath)}";
                return new FontResolver([]);
            }
            path = o.MetricsPath;
        }
        else
        {
            // ⚠ 自動找到的度量檔是 checkout 裡的檔：是符號連結的話不跟（2026-12-25 稽核 F33）。
            //   先問連結 —— MetricsFile.Find 用 File.Exists，那會跟著連結走。
            foreach (var folder in (ReadOnlySpan<string>)[o.Root ?? ".", "."])
                foreach (var name in MetricsFile.FileNames)
                    if (XamlFit.Core.PathLinks.IsLink(Path.Combine(folder, name)))
                    {
                        error = $"{CheckDiagnostics.ConsoleSafe(Path.Combine(folder, name))} is a symbolic link — refusing to follow it " +
                                "(a link in the checkout can point outside it); pass --metrics with the real file";
                        return new FontResolver([]);
                    }
            // 找 xamlfit.fonts.json.gz 或 xamlfit.fonts.json（先 <root> 旁邊、再目前的資料夾；兩個都有用比較新的）
            path = MetricsFile.Find(o.Root ?? ".", ".") ?? MetricsFile.DefaultFileName;
        }

        if (!File.Exists(path))
        {
            // 沒有度量檔不是致命錯誤 —— 所有位置會變成 unmeasurable，
            // 可解析率歸零，然後 exit 3。使用者看到的是「結果不可信」而不是一堆假的零。
            Console.Error.WriteLine(o.Lang.Note(
                "no metrics file found (looked for xamlfit.fonts.json.gz and xamlfit.fonts.json); run 'xamlfit fonts export' first"));
            return new FontResolver([], o.AbsentFonts);
        }

        try
        {
            var mf = MetricsFile.Load(path);
            // `config:`／`metrics:` 這兩個標籤刻意不翻（它們就是旗標名），括號裡的散文翻。
            // generatedOn 是度量檔裡的字串（CI 上是 PR 的一部分）：逃掉再印
            Console.Error.WriteLine($"metrics: {CheckDiagnostics.ConsoleSafe(path)}" +
                o.Lang.Note($" ({mf.Fonts.Count} faces, generated {CheckDiagnostics.ConsoleSafe(mf.GeneratedOn ?? "")})"));
            return new FontResolver(mf.ToMetrics(), o.AbsentFonts, mf.InstalledFamilies);
        }
        catch (Exception ex)
        {
            // ⚠ 例外訊息帶著度量檔裡的字（JSON 剖析器引用的屬性名、家族名）：度量檔在 CI 上是 PR 的一部分（2026-12-25 稽核 F7）
            error = $"cannot read metrics file {CheckDiagnostics.ConsoleSafe(path)}: {CheckDiagnostics.ConsoleSafe(ex.Message)}";
            return new FontResolver([]);
        }
    }

    /// <summary>
    /// 掃描根或 resx 資料夾（或目前的資料夾以下、它上面的某一層）是符號連結時回一句 exit 2 的話；不是回 null。
    /// ⚠ 2026-12-25 稽核 F14：掃描時子資料夾與檔案早就不跟連結，起點本身卻沒問 —— PR 把 <c>src/App</c> 換成指向 runner 上
    ///   別處的連結，整棵別人的樹就被讀進來、字面文字變成 finding 印在 PR 留言裡。規則見 <see cref="XamlFit.Core.PathLinks"/>。
    /// </summary>
    public static string? LinkedDirectory(string path, string what) =>
        XamlFit.Core.PathLinks.FirstLink(path) is { } link
            ? $"{what} goes through a symbolic link: {CheckDiagnostics.ConsoleSafe(link)} — refusing to follow it " +
              "(a link in the checkout can point outside it); pass the real path instead"
            : null;

    /// <summary>
    /// 命令列點名的輸入檔（<c>--baseline</c>、<c>--config</c>、<c>--metrics</c>、畫面入口的三種檔）經過符號連結時回一句 exit 2 的話；
    /// 不是回 null。⚠ 要在 File.Exists／開檔**之前**問：那兩個會跟著連結走（2026-12-26 攻擊面分析 F201–F204）。
    /// 規則見 <see cref="XamlFit.Core.PathLinks.InputLink"/>：路徑在掃描根、目前的資料夾或它的 checkout 裡才查。
    /// </summary>
    public static string? LinkedInput(string path, string what, string? root) =>
        XamlFit.Core.PathLinks.InputLink(path, root) is { } link
            ? $"{what} goes through a symbolic link: {CheckDiagnostics.ConsoleSafe(link)} — refusing to follow it " +
              "(a link in the checkout can point outside it); pass the real path instead"
            : null;

    public static string ToolVersion() =>
        typeof(CommonOptions).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion is { } v
                ? (v.IndexOf('+') > 0 ? v[..v.IndexOf('+')] : v)
                : "0.0.0-dev";
}
