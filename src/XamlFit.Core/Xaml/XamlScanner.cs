using System.Text.RegularExpressions;
using System.Xml.Linq;
using XamlFit.Core.Analysis;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;

namespace XamlFit.Core.Xaml;

public sealed record ScanOptions
{
    public string DefaultFontFamily { get; init; } = "Segoe UI";
    public double DefaultFontSize { get; init; } = 12;
    public IReadOnlyList<string> ExcludeGlobs { get; init; } = [];

    /// <summary>true：專案套了外部佈景也照樣用內建的 Aero2 內距表（使用者自己確認過佈景沒動內距）。</summary>
    public bool TrustDefaultChrome { get; init; }

    /// <summary>
    /// 「把 A 當成 WPF 的 B」：<c>{ "GridEx": "Grid", "MetroWindow": "Window" }</c>。
    /// 給只加了行為、沒改版面與範本的子類別用 —— 使用者自己擔保它跟基底型別排起來一樣。
    /// 鍵是元素的區域名稱。
    /// </summary>
    public IReadOnlyDictionary<string, string> TreatAs { get; init; } = new Dictionary<string, string>();

    /// <summary>使用者宣告的「用屬性產生欄的 Grid 子類別」（見 <see cref="GridPanel"/>）。</summary>
    public IReadOnlyDictionary<string, GridPanel> GridPanels { get; init; } = new Dictionary<string, GridPanel>();

    /// <summary>使用者宣告的「垂直捲軸實際上不會出現」的 ScrollViewer／清單（x:Name）。</summary>
    public IReadOnlyCollection<string> HiddenScrollBars { get; init; } = [];

    /// <summary>使用者宣告的「執行期才知道寬度的控制項最寬多寬」（見 <see cref="ElementMeasurer.DeclaredWidths"/>）。</summary>
    public IReadOnlyDictionary<string, double> ControlWidths { get; init; } = new Dictionary<string, double>();

    /// <summary>Display 模式要檢查的顯示縮放比例（設定檔的 displayScales）。</summary>
    public IReadOnlyList<double> DisplayScales { get; init; } = AllDisplayScales;

    public static readonly IReadOnlyList<double> AllDisplayScales = [1.0, 1.25, 1.5, 1.75, 2.0];

    /// <summary>使用者明確指定了預設字型（設定檔或旗標）。視窗之間對字型的設定不一致時，
    /// 以使用者指定的為準，不再把 UserControl 裡的文字判成「不知道繼承到什麼」。</summary>
    public bool DefaultFontPinned { get; init; }

    /// <summary>同一排的兄弟怎麼算（見 <see cref="RowSharing"/>）。budget 用整排，check 用 WPF 的實際順序。</summary>
    public RowSharing Sharing { get; init; } = RowSharing.WholeRow;

    /// <summary>沒有寫 xml:lang 的元素的語言。WPF 的預設是 en-US；App 在程式碼裡改了預設值時由設定檔指定。</summary>
    public string ElementLanguage { get; init; } = Fonts.FontFallback.DefaultLanguage;

    /// <summary>可以縮小的視窗用 MinWidth 當上界（設定檔的 assumeWindowMinWidth；見 <see cref="WidthResolver.AssumeWindowMinWidth"/>）。</summary>
    public bool AssumeWindowMinWidth { get; init; }

    /// <summary>快顯最寬多寬（設定檔的 popupMaxWidth；見 <see cref="WidthResolver.PopupMaxWidth"/>）。null = 不檢查快顯。</summary>
    public double? PopupMaxWidth { get; init; }

    /// <summary>標題照 Windows 11 實量的標題列檢查（設定檔的 windowTitleBar: "windows11"）。false = 標題是 drawn-by-windows。</summary>
    public bool WindowTitleBarWindows11 { get; init; }

    /// <summary>Visibility 轉換器的鍵 → 綁定的值是 true 還是 false 時看得見（設定檔的 visibilityConverters；見 <see cref="WidthResolver.VisibilityConverters"/>）。</summary>
    public IReadOnlyDictionary<string, bool> VisibilityConverters { get; init; } = new Dictionary<string, bool>();

    /// <summary>
    /// 這個掃描器分析哪一種方言（null = WPF）。設成 "Avalonia" 時只看 Avalonia 的檔，讀進來先經過
    /// <see cref="AvaloniaRewrite"/>，其他方言的檔安靜跳過（由 WPF 那一趟負責點名）。見 <see cref="XamlScanner.Avalonia"/>。
    /// </summary>
    public string? NativeDialect { get; init; }

    /// <summary>
    /// Avalonia 那一趟量的是哪一套主題（<see cref="AvaloniaProject.FluentTheme"/>、<c>SimpleTheme</c>、<c>SemiTheme</c>），
    /// 內距表要是那一套量的。這一趟只分析 App.axaml 套了這一套的檔；FluentTheme 那一趟另外負責沒有 App、
    /// 主題認不得的檔（把擋住的原因講一次，不是每一趟各講一次）。
    /// </summary>
    public string AvaloniaTheme { get; init; } = AvaloniaProject.FluentTheme;

    /// <summary>這套主題在這次宣告的預設字型下量不到的原因（SemiTheme 只在 Inter 下量）；null = 量得到。</summary>
    public string? AvaloniaThemeBlocked { get; init; }
}

/// <summary>一個不是 WPF 的 XAML 檔（WinUI／UWP、Avalonia、MAUI）。不分析，但要講出來。</summary>
public sealed record ForeignFile(string File, string Dialect);

/// <summary>偵測到的外部佈景，以及它影響哪些檔案。</summary>
/// <param name="Profile">套用的量測資料（data/theme-chrome.json 的 id）；null 時 <paramref name="ProfileNote"/> 說為什麼沒套。</param>
public sealed record ThemeUse(string Theme, string DeclaredIn, string Scope)
{
    /// <summary>pack URI（合併的是 ResourceDictionary 時）。</summary>
    public string? Source { get; init; }
    /// <summary>字典型別的 XML 命名空間（&lt;materialDesign:BundledTheme/&gt;）。</summary>
    public string? Namespace { get; init; }
    public string? Profile { get; set; }
    public string? ProfileNote { get; set; }
}

/// <summary>一個合併進來的專案外字典：名稱（組件名或 前綴:型別）、pack URI、字典型別的命名空間。</summary>
internal sealed record ThemeRef(string Name, string? Source, string? Namespace);

public sealed record ScanResult(
    IReadOnlyList<TextSite> Sites,
    int FilesScanned,
    int ParseErrors,
    IReadOnlyList<string> ParseErrorFiles)
{
    /// <summary>
    /// 開了 UseLayoutRounding 的檔案。WPF 把每個尺寸捨入到裝置像素，範本裡一層層的內距各自捨入，
    /// 依內容決定寬度的文字右緣可能被削掉約一個像素 —— CorpusRender 實測 ScreenToGif 編輯器的 Expander 標題，
    /// 旁邊還有 200 px 空間也短了 0.5～1.2 px。工具不模擬像素捨入，只說出來。
    /// </summary>
    public IReadOnlyList<string> LayoutRoundingFiles { get; init; } = [];

    /// <summary>不是 WPF 的 XAML 檔。內距表、預設字型、版面語意都是 WPF 的，套上去只會得到錯的數字。</summary>
    public IReadOnlyList<ForeignFile> ForeignFiles { get; init; } = [];

    /// <summary>專案套用的外部佈景。受影響的檔案裡，標準控制項的內距不再適用內建表。</summary>
    public IReadOnlyList<ThemeUse> ExternalThemes { get; init; } = [];

    /// <summary>XAML 用到、但度量檔裡沒有的字型家族。</summary>
    public IReadOnlyList<string> MissingFonts { get; init; } = [];

    /// <summary>從 XAML 字串資源字典（&lt;sys:String x:Key="…"&gt;）讀到的字串表，一個文化一份。</summary>
    public IReadOnlyList<CultureStrings> Strings { get; init; } = [];

    /// <summary>
    /// 讀不進來的字串表（目前是 WinUI／UWP 的 .resw；.resx 由 CLI 自己讀，見 <c>ResxReader.ReadDirectory</c>）。
    ///
    /// ⚠ 不是「這個語言沒有字串」：檔案在、壞掉了（DTD、合併衝突標記…）。以前 <c>ReadResw</c> 回 null 就跳過，
    ///   那個語言整批從檢查裡消失、退出碼照樣 0（2026-12-24 稽核）。呼叫端要把它當成不可信（exit 3）。
    /// ⚠ <see cref="Only"/> 不縮它：跟 <see cref="Strings"/> 一樣是「工具沒看到什麼」。
    /// </summary>
    public IReadOnlyList<UnreadableStringTable> UnreadableStringTables { get; init; } = [];

    /// <summary>
    /// 把結果縮到 --only 指名的那些檔案或資料夾（專案內相對路徑；root 底下的絕對路徑也收）。
    /// 掃描本身**不能**只掃那幾個檔 —— 樣式、字型、字串表與兄弟元素的寬度都在別的檔案裡，
    /// 只掃一個檔會靜默量錯。所以是「全部掃完、只報一部分」。
    ///
    /// ⚠ 只縮「有檔案歸屬」的那幾項（文字位置、解析失敗、非 WPF 的檔、開了 UseLayoutRounding 的檔）。
    ///   <see cref="MissingFonts"/>、<see cref="ExternalThemes"/>、<see cref="Strings"/> 與
    ///   <see cref="FilesScanned"/> **不縮**：前三個是「工具沒看到什麼」與「這個專案的前提是什麼」，
    ///   而縮小盲區清單是危險的方向（少講一條，使用者就會把「沒分析」讀成「沒問題」）；
    ///   FilesScanned 的意思就是「掃過幾個檔」，而它真的掃了那麼多。
    ///   ⚠ 所以 summary.files 會大於「報告涵蓋的檔數」—— CLI 必須把 --only 印出來說明這件事，
    ///     不然兩個數字擺在一起看起來自相矛盾。
    /// </summary>
    /// <param name="unmatched">對不到任何檔案的那幾個值（原樣）。非空時呼叫端要當成輸入錯誤 ——
    /// 路徑打錯會得到 0 個文字位置，而那是 exit 3，看起來像「這個專案沒有文字」而不是「旗標打錯了」。</param>
    public ScanResult Only(IReadOnlyList<string> only, string root, out List<string> unmatched)
    {
        var wanted = only
            .Select(o => (Given: o, Rel: Rel(Path.IsPathRooted(o) ? Path.GetRelativePath(root, Path.GetFullPath(o)) : o)))
            .ToList();
        var hit = new bool[wanted.Count];

        bool Here(string file)
        {
            var rel = Rel(file);
            var any = false;
            for (var k = 0; k < wanted.Count; k++)
                // 檔案本身，或那個資料夾底下。整段比對（Dialogs 不吃 DialogsOld），不分大小寫（Windows）
                if (string.Equals(rel, wanted[k].Rel, StringComparison.OrdinalIgnoreCase) ||
                    rel.StartsWith(wanted[k].Rel + "/", StringComparison.OrdinalIgnoreCase)) { hit[k] = true; any = true; }
            return any;
        }

        var sites = Sites.Where(s => Here(s.File)).ToList();
        var parseErrorFiles = ParseErrorFiles.Where(Here).ToList();
        var foreign = ForeignFiles.Where(f => Here(f.File)).ToList();
        var rounding = LayoutRoundingFiles.Where(Here).ToList();

        unmatched = [.. wanted.Where((_, k) => !hit[k]).Select(w => w.Given)];

        return this with
        {
            Sites = sites,
            ParseErrors = parseErrorFiles.Count,
            ParseErrorFiles = parseErrorFiles,
            ForeignFiles = foreign,
            LayoutRoundingFiles = rounding,
        };

        static string Rel(string path) => path.Replace(Path.DirectorySeparatorChar, '/').TrimEnd('/');
    }

    /// <summary>
    /// 量兄弟元素時，有幾次用到（或想用卻查不到）在地化字串。
    /// 大於 0 代表版面寬度跟著語言變：check 要用每個語言自己的字串表重掃一次才準。
    /// </summary>
    public int NeighbourTextUses { get; init; }
}

/// <summary>
/// 掃描 XAML，找出所有文字位置並算出它們的可用寬度。
/// </summary>
public sealed partial class XamlScanner
{
    private readonly ChromeTable _chrome;
    private readonly ScanOptions _options;
    private readonly FontResolver? _fonts;

    private WidthResolver _width = null!;
    private StyleIndex _styles = new();
    private string _defaultFont = "Segoe UI";
    private string _language = Fonts.FontFallback.DefaultLanguage;

    // 第一趟的結果。換預設字型或換語言重掃時不必重做。
    private List<string> _files = [];
    private List<string> _rels = [];
    private string?[] _dialects = [];
    private List<ThemeUse> _themes = [];
    private List<CultureStrings> _strings = [];

    /// <summary>這一趟讀不進來的 .resw（掃描根相對路徑）。見 <see cref="ScanResult.UnreadableStringTables"/>。</summary>
    private List<UnreadableStringTable> _unreadableStringTables = [];
    private Dictionary<string, string> _sourceStrings = new(StringComparer.Ordinal);
    private HashSet<string> _stringKeys = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _missingFonts = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="fonts">給得出字型度量時，Grid 的 Auto 欄就解得開（要量子元素的文字寬度），
    /// 沒有度量的字型也會被標成量不到。傳 null 的話那些位置退回 NeedsGrid。</param>
    public XamlScanner(ChromeTable chrome, ScanOptions? options = null, FontResolver? fonts = null)
    {
        _chrome = chrome;
        _options = options ?? new ScanOptions();
        _fonts = fonts;
    }

    public StyleIndex Styles => _styles;

    /// <summary>
    /// 第二趟掃描器：分析 Avalonia 的檔（<see cref="ScanOptions.NativeDialect"/> = "Avalonia"，自己的內距表、字型與預設字級）。
    /// 設了的話這個（WPF 的）掃描器不再把 Avalonia 的檔列成「不是 WPF」，<see cref="Scan"/>／<see cref="Rescan"/>
    /// 會連它一起跑、把結果併在一起。沒設 = Avalonia 的檔照舊點名、不分析（使用者沒宣告預設字型時就是這樣）。
    /// </summary>
    public XamlScanner? Avalonia { get; init; }

    /// <summary>
    /// 第二趟掃描器：分析 WinUI 3 的檔（<see cref="ScanOptions.NativeDialect"/> = <see cref="WinUi3Dialect"/>，
    /// 讀進來先經過 <see cref="WinUiRewrite"/>，內距表是 <c>prototype/WinUiOracle</c> 量的）。設了的話 WinUI 的檔
    /// 不再列成「不是 WPF」。跟 <see cref="Avalonia"/> 同一個形狀。
    /// </summary>
    public XamlScanner? WinUi { get; init; }

    /// <summary>
    /// 其他 Avalonia 主題各一趟（SimpleTheme、SemiTheme：各自的內距表與預設字級），跟 <see cref="Avalonia"/> 同一個形狀。
    /// 每一趟只分析 App.axaml 套了它那一套的檔（<see cref="ScanOptions.AvaloniaTheme"/>），所以一個檔只會被一趟量。
    /// </summary>
    public IReadOnlyList<XamlScanner> AvaloniaThemes { get; init; } = [];

    /// <summary>
    /// UWP 各一趟（系統樣式、WinUI 2.7、WinUI 2.8：各自的內距表，<c>prototype/UwpOracle</c> 量的）。
    /// 哪一趟負責哪個檔由專案檔與 App.xaml 決定（<see cref="UwpDialectOf"/>），所以一個檔只會被一趟量。跟 <see cref="WinUi"/> 同一個形狀。
    /// </summary>
    public IReadOnlyList<XamlScanner> Uwp { get; init; } = [];

    private IEnumerable<XamlScanner> NativePasses()
    {
        if (Avalonia is not null) yield return Avalonia;
        foreach (var theme in AvaloniaThemes) yield return theme;
        if (WinUi is not null) yield return WinUi;
        foreach (var uwp in Uwp) yield return uwp;
    }

    /// <summary>NativeDialect 模式下，別的方言的檔：安靜跳過，不列成 ForeignFiles（另一個掃描器會列）。⚠ 判方言的第一趟一定要讀原樣（SafeXml.Load），不能走 LoadXaml。</summary>
    private const string SkipDialect = "\u0000skip";

    private AvaloniaProject? _avaloniaProject;

    /// <summary>讀一個 XAML 檔；Avalonia 那一趟讀進來就改寫（<see cref="AvaloniaRewrite"/>）。</summary>
    private XDocument LoadXaml(string path, string rel, bool lineInfo = false)
    {
        var doc = SafeXml.Load(path, lineInfo);
        if (IsWinUiFamily(_options.NativeDialect)) WinUiRewrite.Rewrite(doc, _uidScopes.GetValueOrDefault(rel));
        else if (_options.NativeDialect is not null) AvaloniaRewrite.Rewrite(doc, _avaloniaProject, rel, _chrome.FontWeights);
        return doc;
    }

    // ⚠ 跟著 _styles 一起重建（Scan 會換掉 _styles，這個拿著舊的就等於解不開任何資源引用的高度）
    private HeightResolver _heights = new(new StyleIndex());

    /// <summary>
    /// 會顯示文字的元素 → 文字放在哪個屬性。用**後綴**比對，長的優先：
    /// 第三方控制項庫幾乎都沿用 WPF 的命名（<c>mah:MetroTabItem</c>、<c>ui:Button</c>）。
    /// 第一版用精確名稱，第三方控制項上的文字整批沒被看到 —— 那不是「量不到」，是「不知道它存在」。
    /// </summary>
    private static readonly (string Suffix, string Property)[] TextElements =
    [
        ("HeaderedContentControl", "Header"),
        ("GridViewColumn", "Header"),
        ("StatusBarItem", "Content"),
        ("ComboBoxItem", "Content"),
        ("ListBoxItem", "Content"),
        ("TreeViewItem", "Header"),
        ("AccessText", "Text"),
        ("TextBlock", "Text"),
        ("CheckBox", "Content"),
        ("GroupBox", "Header"),
        ("Expander", "Header"),
        ("MenuItem", "Header"),
        ("TabItem", "Header"),
        ("Button", "Content"),
        ("Label", "Content"),
    ];

    internal static string? TextPropertyOf(string local)
    {
        if (local.Contains('.', StringComparison.Ordinal)) return null;
        if (local == "Run") return "Text";
        if (WidthResolver.ColumnHeaderKey(local) is not null) return "Header";

        foreach (var (suffix, property) in TextElements)
            if (local.EndsWith(suffix, StringComparison.Ordinal)) return property;
        return null;
    }

    public ScanResult Scan(string root)
    {
        Prepare(root);
        return Rescan(_options.DefaultFontFamily, null, _options.ElementLanguage);
    }

    /// <summary>
    /// 第一趟：方言、樣式、字串字典、外部佈景。跟預設字型與語言無關，做一次就好。
    /// </summary>
    private void Prepare(string root)
    {
        foreach (var pass in NativePasses()) pass.Prepare(root);
        _unreadableStringTables = [];

        var files = EnumerateXaml(root).ToList();
        var rels = files.Select(f => Rel(root, f)).ToList();
        var native = _options.NativeDialect;
        var originals = native is null ? null : new XDocument?[files.Count];

        // ── 第一趟：方言、樣式、字串字典、外部佈景 ──
        // ⚠ 一定要先收齊再算。字型大小與版面內距大量寫在樣式裡，不先收就會用預設值去量
        //   （實查：QuillNest 的 SectionHint 設 FontSize=11，用預設 12 量出一個「已經溢出 2.9px」的假警報）。
        //   重新 parse 一次比把上千份 XDocument 抱在記憶體裡便宜。
        _styles = new StyleIndex { SystemScrollBarWidth = _chrome.ScrollBarWidth };
        _heights = new HeightResolver(_styles);
        var dialects = new string?[files.Count];           // null = WPF
        var marked = new bool[files.Count];
        var hosting = new HostingInfo?[files.Count];       // 誰裝誰（UserControl 的字型要往宿主找）
        var themeDeclarations = new List<(int File, ThemeRef Theme, bool AppWide)>();
        var appDirs = new List<string>();
        var stringTables = new List<(string Rel, string Culture, Dictionary<string, string> Values)>();

        for (var i = 0; i < files.Count; i++)
        {
            XDocument doc;
            try { doc = SafeXml.Load(files[i]); }
            catch (Exception) { continue; /* 第二趟會記成 parse error */ }
            if (doc.Root is null) continue;

            (dialects[i], marked[i]) = DialectOf(doc.Root);
            if (originals is not null) originals[i] = doc;
        }

        ResolveAmbiguousDialects(rels, dialects, marked);
        SeparateWinUi(root, rels, dialects);

        if (native is not null)
        {
            // 只留這一趟的方言；專案層級的主題與樣式要在改寫任何一份檔之前收齊（樣式可以寫在任何一個檔裡）
            var nativeDocs = new List<(XDocument, string)>();
            for (var i = 0; i < files.Count; i++)
            {
                // ⚠ 解析失敗的檔也照鄰居投票分到某個方言：分到這一趟的要留著（Rescan 讀不進來會記成解析失敗），
                //   不然兩趟都跳過它、一個壞掉的檔就靜靜消失了（測試抓到的）
                if (dialects[i] == native) { dialects[i] = null; if (originals![i] is { } d) nativeDocs.Add((d, rels[i])); }
                else dialects[i] = SkipDialect;
            }
            if (!IsWinUiFamily(native))
            {
                _avaloniaProject = AvaloniaProject.Collect(nativeDocs, _chrome.ThemeResourceKeys, _options.AvaloniaTheme, _options.AvaloniaThemeBlocked);
                // 一套主題一趟：App 套了別的量過的主題 → 那一趟負責；沒有 App、主題認不得 → FluentTheme 那一趟負責（擋住的原因只講一次）
                for (var i = 0; i < files.Count; i++)
                    if (dialects[i] is null && !OwnsTheme(_avaloniaProject.ThemeOf(rels[i]))) dialects[i] = SkipDialect;
            }
        }

        // WinUI 那幾趟：x:Uid 的字從所屬專案的 .resw 來（XamlScanner.Resw.cs）。要在改寫任何一份檔之前收：改寫要用範圍
        if (IsWinUiFamily(native)) CollectResw(root, rels, dialects, stringTables);

        for (var i = 0; i < files.Count; i++)
        {
            if (dialects[i] is not null) continue;

            XDocument doc;
            try { doc = LoadXaml(files[i], rels[i]); }
            catch (Exception) { continue; }
            if (doc.Root is null) continue;

            ApplyAliases(doc);
            doc.AddAnnotation(new SourceFile(rels[i]));
            _styles.Add(doc, rels[i]);
            hosting[i] = HostingOf(doc.Root);

            var rootName = doc.Root.Name.LocalName;
            if (rootName == "Application") appDirs.Add(DirOf(rels[i]));

            // ⚠ Avalonia 那一趟不找 WPF 的外部佈景：它的 ResourceInclude／StyleInclude 由 AvaloniaProject 判
            //   （範圍是那個 App 的資料夾、只擋從掃描範圍外引進的）。這裡照 WPF 的規則找，會把專案自己的
            //   MergeResourceInclude 當成「外部佈景」，再印 WPF 的「宣告 chrome、--assume-default-theme」建議 ——
            //   那兩個在 Avalonia 那一趟都不生效（語料 avsamples 實跑）
            if (_options.NativeDialect is null)
                foreach (var theme in ExternalThemesIn(doc.Root, rels))
                    themeDeclarations.Add((i, theme, rootName is "Application" or "ResourceDictionary"));

            if (ReadStringTable(doc.Root) is { Count: > 0 } table)
                stringTables.Add((rels[i], CultureOfDictionary(files[i]), table));
        }

        _styles.SetProjectDirectories(appDirs);

        var strings = MergeStringTables(stringTables);
        _stringKeys = [.. strings.SelectMany(s => s.Values.Keys)];
        _sourceStrings = SourceStrings(strings);

        ComputeHostFonts(files, rels, dialects, appDirs, hosting);

        _files = files;
        _rels = rels;
        _dialects = dialects;
        _themes = ScopeThemes(themeDeclarations, rels, appDirs);
        _profiles.Clear();
        AssignProfiles(_themes, root);
        _styles.ThemeOfFile = rel => ProfileFor(rel, _themes);
        _strings = strings;
    }

    /// <summary>
    /// 第二趟：文字位置。可以用不同的預設字型與字串表重跑（要先 <see cref="Scan"/> 過一次）。
    ///
    /// 為什麼要重跑：同一排的兄弟元素也是在地化字串時（一排按鈕、標籤加輸入框），
    /// 留給這個位置的寬度取決於**兄弟在那個語言有多寬**。而沒寫 FontFamily 的文字用的字型
    /// 也跟著 Windows 的語言走（見 <see cref="CultureFonts"/>）。
    /// </summary>
    /// <param name="strings">資源鍵 → 這個語言的文字。null = 只用掃描時找到的來源語言字串。</param>
    /// <param name="language">沒寫 xml:lang 的元素的語言（null = 設定的預設）。</param>
    public ScanResult Rescan(string defaultFontFamily, IReadOnlyDictionary<string, string>? strings, string? language = null)
    {
        _language = language ?? _options.ElementLanguage;
        var files = _files;
        var rels = _rels;
        var dialects = _dialects;
        var themes = _themes;
        _defaultFont = defaultFontFamily;

        var measurer = _fonts is null
            ? null
            : new ElementMeasurer(_fonts, _styles, _chrome, defaultFontFamily, _options.DefaultFontSize)
            {
                DefaultLanguage = _language,
                DeclaredWidths = _options.ControlWidths,
                DisplayScales = _options.DisplayScales,
                ResourceText = key =>
                    strings is not null && strings.TryGetValue(key, out var localized) ? localized
                    : _sourceStrings.TryGetValue(key, out var source) ? source
                    : null,
            };
        _width = new WidthResolver(_chrome, _styles, measurer)
        {
            Sharing = _options.Sharing,
            AssumeWindowMinWidth = _options.AssumeWindowMinWidth,
            PopupMaxWidth = _options.PopupMaxWidth,
            VisibilityConverters = _options.VisibilityConverters,
        };
        var hostDocs = new Dictionary<string, XDocument?>(StringComparer.Ordinal);
        _width.PlacementsOf = root => PlacementsOf(root, hostDocs);
        _measurer = measurer;
        _missingFonts.Clear();

        // ── 第二趟：文字位置 ──
        var sites = new List<TextSite>();
        var errors = new List<string>();
        var foreign = new List<ForeignFile>();
        var rounding = new List<string>();

        for (var i = 0; i < files.Count; i++)
        {
            // 另一個掃描器的檔：解析失敗與方言都由負責它的那一趟算（不然解析失敗會算兩次）
            if (dialects[i] == SkipDialect) continue;
            if (NativePasses().Any(p => dialects[i] == p._options.NativeDialect)) continue;

            XDocument doc;
            try { doc = LoadXaml(files[i], rels[i], lineInfo: true); }
            catch (Exception) { errors.Add(rels[i]); continue; }
            if (doc.Root is null) continue;

            if (dialects[i] is { } dialect)
            {
                foreign.Add(new ForeignFile(rels[i], dialect));
                continue;
            }

            ApplyAliases(doc);
            doc.AddAnnotation(new SourceFile(rels[i]));
            if (!_options.TrustDefaultChrome && ThemeFor(rels[i], themes) is { } themeName)
                doc.AddAnnotation(new ExternalTheme(themeName, ProfileFor(rels[i], themes)));

            // ToList：ToolTip 的字型要在一個暫時掛上去的 <ToolTip> 上讀（見 TryToolTipSite），列舉中不能改文件
            foreach (var el in doc.Root.DescendantsAndSelf().ToList())
            {
                var site = TrySite(el, rels[i]);
                if (site is not null) sites.Add(site);
                if (TryToolTipSite(el, rels[i]) is { } tip) sites.Add(tip);
                if (TryWatermarkSite(el, rels[i]) is { } mark) sites.Add(mark);
                if (TryTitleSite(el, rels[i]) is { } title) sites.Add(title);
            }
            // Avalonia 與 WinUI 的版面捨入有建模（文字寬度進位，FontResolver.RoundUpScales），不必另外講
            if (_options.NativeDialect is null
                && doc.Root.DescendantsAndSelf().Any(e => string.Equals((string?)e.Attribute("UseLayoutRounding"), "True", StringComparison.OrdinalIgnoreCase)))
                rounding.Add(rels[i]);
        }

        // Avalonia 的文字用 Avalonia 的字型解析器與預設字型量（分析器看 TextSite.Fonts）
        if (_options.NativeDialect is { } nativeDialect)
            foreach (var s in sites)
            {
                s.Platform = nativeDialect;
                s.Fonts = _fonts;
                s.DefaultFontFamily = defaultFontFamily;
            }

        var result = new ScanResult(sites, files.Count, errors.Count, errors)
        {
            ForeignFiles = foreign,
            ExternalThemes = _options.TrustDefaultChrome ? [] : themes,
            MissingFonts = [.. _missingFonts],
            Strings = _strings,
            UnreadableStringTables = _unreadableStringTables,
            NeighbourTextUses = (measurer?.ResourceLookups ?? 0) + (measurer?.ResourceMisses ?? 0),
            LayoutRoundingFiles = rounding,
        };
        foreach (var native in NativePasses())
            result = Merge(result, native.Rescan(native._options.DefaultFontFamily, strings, language));
        return result;
    }

    private bool OwnsTheme(string? theme) =>
        theme == _options.AvaloniaTheme || (theme is null && _options.AvaloniaTheme == AvaloniaProject.FluentTheme);

    /// <summary>
    /// 第二趟（Avalonia、WinUI）的結果併進來。預設字型是那一趟自己的（不跟著 Windows 的語言走），字串與元素語言照這一次的。
    /// </summary>
    private static ScanResult Merge(ScanResult result, ScanResult ava) =>
        result with
        {
            Sites = [.. result.Sites, .. ava.Sites],
            ParseErrors = result.ParseErrors + ava.ParseErrors,
            ParseErrorFiles = [.. result.ParseErrorFiles, .. ava.ParseErrorFiles],
            ForeignFiles = [.. result.ForeignFiles, .. ava.ForeignFiles],
            ExternalThemes = [.. result.ExternalThemes, .. ava.ExternalThemes],
            MissingFonts = [.. result.MissingFonts.Union(ava.MissingFonts, StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
            Strings = [.. result.Strings, .. ava.Strings],
            UnreadableStringTables = [.. result.UnreadableStringTables.Union(ava.UnreadableStringTables)],
            NeighbourTextUses = result.NeighbourTextUses + ava.NeighbourTextUses,
        };

    private const string WpfNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>會從宿主視窗繼承下來、而且影響文字寬度的屬性。</summary>
    private static readonly string[] HostInherited =
        ["FontFamily", "FontSize", "FontWeight", "FontStyle", "FontStretch", "TextOptions.TextFormattingMode"];

    /// <summary>
    /// UserControl 與 Page 裡沒有自己設定字型的文字，用的是**裝它的視窗**的字型 —— 而那個視窗在別的檔案裡。
    ///
    /// ⚠ 自我檢驗抓到的（MaterialDesign 的示範程式）：主視窗設了字型，各個分頁是獨立的 UserControl 檔案。
    ///   第一版每個檔案各自從預設值（Segoe UI 12）算起，等於把整個 App 的字型設定丟掉。
    ///
    /// 哪個控制項裝在哪個視窗裡，**從 XAML 看得到**：UserControl 的根元素有 <c>x:Class</c>，放它的檔案寫
    /// <c>&lt;views:CanvasView/&gt;</c>（命名空間是 <c>clr-namespace:</c>）。所以先照這張圖找：
    ///   - 在放它的那個元素上算繼承值（它自己設的、它祖先設的、宿主檔案根元素設的）；
    ///     宿主自己也是 UserControl 就再往它的宿主找，一路到視窗
    ///   - 每個放它的地方算出來都一樣 → 就是它；不一樣、或有一個算不出來（放在資源字典裡、循環）→ **不知道**，
    ///     原因裡列出是哪幾個檔案不一致
    ///
    /// ⚠ 回報 2（ZeroCel）：主視窗沒設字型、兩個對話框設 Segoe UI，第一版因為「視窗們不一致」把三個 UserControl 的
    ///   100 處全部擋掉 —— 但它們只被放在主視窗裡（CanvasView、ToolStripView 直接放，ToolbarView 經 ToolOptionsView），
    ///   順著放置關係看就知道。
    ///
    /// 沒有任何 XAML 放它（程式碼 new 出來、Frame.Source 載入、沒有 x:Class）時才退回「同一個應用程式裡所有視窗的共識」：
    ///   - 視窗們都沒設 → 沒人設定，用預設值
    ///   - 視窗們設的值都一樣 → 就是它
    ///   - 設得不一樣、或有的讀不出來 → **不知道**（除非使用者自己指定了預設字型）
    /// 專案裡一個視窗都沒有（純控制項庫）時無從得知，當成沒人設定 —— 這是假設，文件裡有寫。
    /// </summary>
    private void ComputeHostFonts(List<string> files, List<string> rels, string?[] dialects, List<string> appDirs, HostingInfo?[] hosting)
    {
        string ProjectOf(string rel)
        {
            var best = "";
            foreach (var dir in appDirs)
                if (rel.StartsWith(dir, StringComparison.Ordinal) && dir.Length > best.Length) best = dir;
            return best;
        }

        // 專案裡有 x:Class、不是視窗的根元素（UserControl、Page…）：放進別的 XAML 的候選
        var hostedClasses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var h in hosting)
            if (h is { Class: not null, IsWindow: false } && h.RootName is not ("Application" or "ResourceDictionary"))
                hostedClasses.Add(h.Class);

        // 類別 → 放它的檔案（寬度解析時從放它的元素接著往上走，見 WidthResolver.PlacementsOf）
        _placedIn = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (var i = 0; i < files.Count; i++)
            if (dialects[i] is null && hosting[i] is { } info)
                foreach (var cls in info.Uses)
                    if (hostedClasses.Contains(cls))
                    {
                        if (!_placedIn.TryGetValue(cls, out var list)) _placedIn[cls] = list = [];
                        list.Add(rels[i]);
                    }

        // (專案, 屬性) → 各個視窗的答案
        var declared = new Dictionary<(string Project, string Property), List<Resolved>>();
        // (類別, 屬性) → 每一個放它的地方算出來的值
        var placements = new Dictionary<(string Class, string Property), List<Placement>>();
        _styles.InheritedFromHost = null;

        for (var i = 0; i < files.Count; i++)
        {
            if (dialects[i] is not null) continue;
            var h = hosting[i];
            var isWindow = h?.IsWindow ?? false;
            var places = h is not null && h.Uses.Overlaps(hostedClasses);
            if (!isWindow && !places) continue;

            XDocument doc;
            try { doc = LoadXaml(files[i], rels[i]); }
            catch (Exception) { continue; }
            if (doc.Root is null) continue;

            ApplyAliases(doc);
            doc.AddAnnotation(new SourceFile(rels[i]));

            if (isWindow)
            {
                var project = ProjectOf(rels[i]);
                foreach (var property in HostInherited)
                {
                    if (!declared.TryGetValue((project, property), out var list))
                        declared[(project, property)] = list = [];
                    list.Add(_styles.ResolveEx(doc.Root, property, inheritable: false));
                }
            }

            if (!places) continue;
            foreach (var el in doc.Root.Descendants())
            {
                if (el.Name.LocalName.Contains('.', StringComparison.Ordinal)) continue;
                if (ClrClassOf(el) is not { } cls || !hostedClasses.Contains(cls)) continue;
                foreach (var property in HostInherited)
                {
                    if (!placements.TryGetValue((cls, property), out var list))
                        placements[(cls, property)] = list = [];
                    // 這裡 InheritedFromHost 還是 null：走到宿主檔案的根元素就停，根元素自己是不是視窗之後再看
                    list.Add(new Placement(rels[i], h!, _styles.ResolveEx(el, property, inheritable: true)));
                }
            }
        }

        var consensus = new Dictionary<(string Project, string Property), Resolved>();
        foreach (var (key, answers) in declared)
        {
            Resolved result;
            if (answers.FirstOrDefault(a => a.IsUnreadable) is { IsUnreadable: true })
                result = Resolved.Unknown($"the hosting window sets {key.Property} to something this tool cannot read");
            else if (answers.All(a => a.Kind == ResolveKind.NotSet))
                result = Resolved.NotSet;
            else if (answers.All(a => a.IsValue && a.Value == answers[0].Value))
                result = answers[0];
            else
            {
                var values = string.Join(", ", answers.Select(a => a.IsValue ? a.Value : "(not set)").Distinct().Take(4));
                result = Resolved.Unknown(
                    $"windows in this project set different {key.Property} values ({values}), and an inherited value depends on " +
                    "which window hosts this control (no XAML file in the project places it, so the host is unknown); " +
                    "set defaultFontFamily/defaultFontSize in xamlfit.config.json to pin it");
            }

            consensus[key] = Pinned(result, key.Property);
        }

        Resolved ConsensusFor(string file, string property) =>
            consensus.TryGetValue((ProjectOf(file), property), out var answer) ? answer : Resolved.NotSet;

        var memo = new Dictionary<(string Class, string Property), Resolved>();

        // 順著「誰放它」往上找到視窗。回 null = 沒有任何 XAML 放它，退回視窗的共識
        Resolved? FromPlacements(string cls, string property, HashSet<string> visiting)
        {
            if (memo.TryGetValue((cls, property), out var known)) return known;
            if (!placements.TryGetValue((cls, property), out var list)) return null;
            // ⚠ 資安稽核 F50：一層 UserControl 遞迴一次。沒有上限時幾千個小檔案串成一條鏈就把堆疊用完，
            //   整支工具死掉、不出報告（StackOverflow 接不住）。visiting 就是目前這條鏈上的類別
            if (visiting.Count >= MaxHostingDepth)
                return Resolved.Unknown(
                    $"<{cls}> is placed in a hosting chain more than {MaxHostingDepth} user controls deep, so the {property} it inherits is unknown");
            if (!visiting.Add(cls))
                return Resolved.Unknown($"<{cls}> is placed inside itself (the hosting chain is circular), so the {property} it inherits is unknown");

            var answers = new List<(string File, Resolved R)>();
            foreach (var p in list)
            {
                var r = p.Local;
                if (r.IsUnreadable)
                    r = Resolved.Unknown($"where <{cls}> is placed ({p.File}), {property} is not statically readable: {r.Why}");
                else if (r.Kind == ResolveKind.NotSet)
                {
                    if (p.Host.IsWindow) r = Resolved.NotSet;
                    else if (p.Host.Class is { } hostClass && hostedClasses.Contains(hostClass))
                        r = FromPlacements(hostClass, property, visiting) ?? ConsensusFor(p.File, property);
                    else
                        r = Resolved.Unknown($"<{cls}> is placed in {p.File}, whose root <{p.Host.RootName}> is not a window, so the {property} it inherits is unknown");
                }
                answers.Add((p.File, r));
            }
            visiting.Remove(cls);

            Resolved result;
            if (answers.FirstOrDefault(a => a.R.IsUnreadable).R is { IsUnreadable: true } unknown)
                result = unknown;
            else if (answers.All(a => a.R.Kind == ResolveKind.NotSet))
                result = Resolved.NotSet;
            else if (answers.All(a => a.R.IsValue && a.R.Value == answers[0].R.Value))
                result = answers[0].R;
            else
            {
                var values = string.Join(", ", answers.Select(a => $"{a.File}: {(a.R.IsValue ? a.R.Value : "(not set)")}").Distinct().Take(4));
                result = Resolved.Unknown(
                    $"the files that place <{cls}> give it different {property} values ({values}); " +
                    "set defaultFontFamily/defaultFontSize in xamlfit.config.json to pin it");
            }

            return memo[(cls, property)] = Pinned(result, property);
        }

        _styles.InheritedFromHost = (element, property) =>
        {
            var root = element.Document?.Root;
            if (root is null || IsWindowRoot(root)) return Resolved.NotSet;

            var file = element.Document?.Annotation<SourceFile>()?.Path ?? "";
            var cls = ((string?)root.Attribute(XClass))?.Trim();
            return (cls is not null ? FromPlacements(cls, property, []) : null) ?? ConsensusFor(file, property);
        };
    }

    /// <summary>
    /// 字型往上找宿主（UserControl 放在 UserControl 裡…放在視窗裡）最多找幾層。超過的是「不知道」（量不到，有原因）。
    /// 真實專案是個位數（版面那一邊的 WidthResolver.ViaPlacements 只找 6 層）；這個上限只擋惡意的長鏈。
    /// </summary>
    internal const int MaxHostingDepth = 64;

    /// <summary>類別（x:Class）→ 放它的檔案（相對路徑）。ComputeHostFonts 算出來，Rescan 用。</summary>
    private Dictionary<string, List<string>> _placedIn = new(StringComparer.Ordinal);

    /// <summary>
    /// 給 <see cref="WidthResolver.PlacementsOf"/>：這份檔案的根被放在哪些元素裡。放它的檔案每次 Rescan 只載入一次
    ///（照第二趟同樣的方式：別名、來源檔、外部佈景），跨檔案的解析就用正式的樣式索引與內距表。
    /// </summary>
    private IReadOnlyList<(XElement Element, string File)>? PlacementsOf(XElement root, Dictionary<string, XDocument?> cache)
    {
        var cls = ((string?)root.Attribute(XClass))?.Trim();
        if (cls is null || !_placedIn.TryGetValue(cls, out var hosts)) return null;

        var found = new List<(XElement, string)>();
        foreach (var rel in hosts)
        {
            if (!cache.TryGetValue(rel, out var doc))
            {
                var i = _rels.IndexOf(rel);
                try { doc = i < 0 ? null : LoadXaml(_files[i], rel, lineInfo: true); }
                catch (Exception) { doc = null; }
                if (doc?.Root is not null)
                {
                    ApplyAliases(doc);
                    doc.AddAnnotation(new SourceFile(rel));
                    if (!_options.TrustDefaultChrome && ThemeFor(rel, _themes) is { } themeName)
                        doc.AddAnnotation(new ExternalTheme(themeName, ProfileFor(rel, _themes)));
                }
                cache[rel] = doc;
            }
            if (doc?.Root is null) continue;
            foreach (var el in doc.Root.Descendants())
                if (!el.Name.LocalName.Contains('.', StringComparison.Ordinal) && ClrClassOf(el) == cls)
                    found.Add((el, rel));
        }
        return found;
    }

    /// <summary>使用者指定了預設字型：家族與字級的不一致以使用者說的為準。</summary>
    private Resolved Pinned(Resolved result, string property) =>
        result.IsUnreadable && _options.DefaultFontPinned && property is "FontFamily" or "FontSize" ? Resolved.NotSet : result;

    /// <summary>一份檔案在「誰裝誰」的圖裡的位置：根元素的 x:Class、是不是視窗、它放了專案裡的哪些類別。</summary>
    private sealed record HostingInfo(string? Class, bool IsWindow, string RootName, HashSet<string> Uses);

    /// <summary>一個放了 UserControl 的地方：在哪個檔案、那個檔案的根是什麼、在放它的元素上算出來的繼承值（到根為止）。</summary>
    private sealed record Placement(string File, HostingInfo Host, Resolved Local);

    private static readonly XName XClass = XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static HostingInfo HostingOf(XElement root)
    {
        var uses = new HashSet<string>(StringComparer.Ordinal);
        foreach (var el in root.Descendants())
        {
            if (el.Name.LocalName.Contains('.', StringComparison.Ordinal)) continue;
            if (ClrClassOf(el) is { } full) uses.Add(full);
        }
        return new(((string?)root.Attribute(XClass))?.Trim(), IsWindowRoot(root), root.Name.LocalName, uses);
    }

    /// <summary>元素的完整類別名（命名空間是 <c>clr-namespace:</c> 時）。assembly 不比 —— x:Class 也沒寫它。</summary>
    private static string? ClrClassOf(XElement el)
    {
        var ns = el.Name.NamespaceName;
        if (!ns.StartsWith("clr-namespace:", StringComparison.Ordinal)) return null;
        var end = ns.IndexOf(';');
        var clr = (end < 0 ? ns["clr-namespace:".Length..] : ns["clr-namespace:".Length..end]).Trim();
        return clr.Length == 0 ? el.Name.LocalName : clr + "." + el.Name.LocalName;
    }

    /// <summary>
    /// 使用者宣告「垂直捲軸不會出現」的元素：當成 VerticalScrollBarVisibility="Hidden"（不佔寬度）。
    /// ScrollViewer 改它自己的屬性；清單（ListBox、TreeView…）改附加屬性 ScrollViewer.VerticalScrollBarVisibility。
    /// </summary>
    private static void HideScrollBars(XDocument doc, IReadOnlyCollection<string> names)
    {
        if (names.Count == 0 || doc.Root is null) return;
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var e in doc.Descendants().ToList())
        {
            var name = (string?)e.Attribute(x + "Name") ?? (string?)e.Attribute("Name");
            if (name is null || !names.Contains(name)) continue;
            foreach (var child in e.Elements().Where(c => c.Name.LocalName.EndsWith(".VerticalScrollBarVisibility", StringComparison.Ordinal)).ToList())
                child.Remove();
            if (e.Name.LocalName.EndsWith("ScrollViewer", StringComparison.Ordinal))
                e.SetAttributeValue("VerticalScrollBarVisibility", "Hidden");
            else
                e.SetAttributeValue("ScrollViewer.VerticalScrollBarVisibility", "Hidden");
        }
    }

    /// <summary>根元素是不是視窗（含第三方的 MetroWindow、FluentWindow…）。</summary>
    private static bool IsWindowRoot(XElement root) =>
        root.Name.LocalName.EndsWith("Window", StringComparison.Ordinal);

    /// <summary>
    /// 套用使用者宣告的「把 A 當成 B」：直接把元素改名成 WPF 的 B，之後的規則就一視同仁。
    /// 屬性元素一起改（&lt;controls:GridEx.ColumnDefinitions&gt; → &lt;Grid.ColumnDefinitions&gt;）。
    /// </summary>
    private void ApplyAliases(XDocument doc)
    {
        GridPanel.Rewrite(doc, _options.GridPanels);
        HideScrollBars(doc, _options.HiddenScrollBars);
        if (_options.TreatAs.Count == 0 || doc.Root is null) return;

        foreach (var el in doc.Root.DescendantsAndSelf().ToList())
        {
            var local = el.Name.LocalName;
            var dot = local.IndexOf('.');
            var head = dot < 0 ? local : local[..dot];
            if (!_options.TreatAs.TryGetValue(head, out var target)) continue;

            el.Name = XName.Get(dot < 0 ? target : target + local[dot..], WpfNamespace);
        }
    }

    private static string Rel(string root, string file) =>
        Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string DirOf(string rel)
    {
        var slash = rel.LastIndexOf('/');
        return slash < 0 ? "" : rel[..(slash + 1)];
    }

    // ───────────────────────── 方言 ─────────────────────────

    /// <summary>
    /// 這份 XAML 是哪一種。回傳 (方言或 null=WPF, 有沒有明確的記號)。
    ///
    /// ⚠ 全面重讀時發現：語料裡的 WinUI-Gallery 一直被當成 WPF 在算，還報出「可解析率 99.2%」。
    ///   WinUI 的預設字級是 14 不是 12、Button 的內距是 22 不是 4、版面語意也不一樣 ——
    ///   那 99.2% 的每一個數字都是錯的。**量錯比量不到糟。**
    ///
    /// WinUI／UWP 與 WPF 的預設命名空間是同一個 URI，唯一可靠的記號是
    /// <c>xmlns:x="using:…"</c>（WinUI／UWP）對 <c>clr-namespace:</c>（WPF）。
    /// 兩種記號都沒有的檔案交給 <see cref="ResolveAmbiguousDialects"/> 看鄰居決定。
    /// </summary>
    /// <summary>
    /// 這支工具認得、但不分析的方言 —— 根元素的命名空間 URI 裡的記號 → 報告裡顯示的名字。
    ///
    /// ⚠ **這張表與 <c>--rules</c> 印的框架一節必須是同一份。** 兩邊各寫一次的話，加一種方言
    ///   就會變成「報告點得出名字、但問它支援什麼的人看不到」—— 而那正是使用者沒辦法知道
    ///   工具讀不讀他的專案的方式。<c>RulesTests</c> 走這張表的每一筆去問目錄，漏一個就紅。
    ///
    /// ⚠ WinUI／UWP 不在這張表裡，因為它認不出來的方式不一樣：它跟 WPF **共用同一個預設命名空間
    ///   URI**，唯一的記號是 <c>xmlns:x="using:…"</c> 對 <c>clr-namespace:</c>，兩種記號都沒有的小檔案
    ///   還要看鄰居（<see cref="ResolveAmbiguousDialects"/>）。目錄那一節照樣要提它。
    /// </summary>
    internal static readonly (string Marker, string Name)[] ForeignDialects =
    [
        ("avaloniaui", "Avalonia"),
        ("/dotnet/2021/maui", ".NET MAUI"),
        ("xamarin.com/schemas", "Xamarin.Forms"),
    ];

    /// <summary>命名空間記號認不出來的那一種：見 <see cref="ForeignDialects"/> 的第二個警示。</summary>
    public const string WinUiDialect = "WinUI/UWP";

    /// <summary>
    /// <see cref="WinUiDialect"/> 裡專案檔宣告了 WinUI 3 的那些（<see cref="SeparateWinUi"/>）。
    /// <c>prototype/WinUiOracle</c> 量的是 Windows App SDK 1.7 的預設主題。
    /// </summary>
    public const string WinUi3Dialect = "WinUI 3";

    /// <summary>UWP、App.xaml 沒有 XamlControlsResources：作業系統的 Windows.UI.Xaml 樣式（<see cref="ChromeTable.UwpSystem"/>）。</summary>
    public const string UwpSystemDialect = "UWP";

    /// <summary>UWP、App.xaml 合併了 WinUI 2.7 的 XamlControlsResources（<see cref="ChromeTable.UwpWinUi27"/>）。</summary>
    public const string UwpWinUi27Dialect = "UWP + WinUI 2.7";

    /// <summary>UWP、App.xaml 合併了 WinUI 2.8 的 XamlControlsResources（<see cref="ChromeTable.UwpWinUi28"/>）。</summary>
    public const string UwpWinUi28Dialect = "UWP + WinUI 2.8";

    /// <summary>量的是 WinUI 那一套 XAML（<see cref="WinUiRewrite"/>、WinUI 的版面規則）的方言：WinUI 3 與量過的三種 UWP。</summary>
    public static bool IsWinUiFamily(string? dialect) =>
        dialect is WinUi3Dialect or UwpSystemDialect or UwpWinUi27Dialect or UwpWinUi28Dialect;

    /// <summary>
    /// WinUI 3 與 UWP 的 XAML 長得一樣（同一個預設命名空間、同樣用 <c>using:</c>），內距卻不一樣
    /// （UWP 的 Button 內距 8,4,8,5，WinUI 3 是 11,5,11,6）。分得開的只有專案檔：最近的 .csproj／.vbproj／.vcxproj
    /// （或它吃到的最近一份 Directory.Build.props）寫了 <c>Microsoft.WindowsAppSDK</c> 或 <c>&lt;UseWinUI&gt;true</c>。
    /// ⚠ 往上找不到專案檔、Uno（<c>Uno.Sdk</c>：別的平台不是 WinUI 畫的）→ 維持 <see cref="WinUiDialect"/>、點名不分析。
    ///   猜成 WinUI 3 的話是拿別的框架的內距去量，錯在哪一邊都說不準；XamlKeys 的 ProjectIndex 判同一件事，記號照它的。
    /// 專案檔說是 UWP 的，再照 App.xaml 分成量過的三種（<see cref="UwpDialectOf"/>）；量不了的寫成帶原因的方言名，照樣點名不分析。
    /// </summary>
    private static void SeparateWinUi(string root, List<string> rels, string?[] dialects)
    {
        var byDir = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (var i = 0; i < rels.Count; i++)
        {
            if (dialects[i] != WinUiDialect) continue;
            var dir = Path.GetDirectoryName(Path.Combine(fullRoot, rels[i])) ?? fullRoot;
            if (!byDir.TryGetValue(dir, out var kind)) byDir[dir] = kind = WinUiKind(fullRoot, dir);
            if (kind is not null) dialects[i] = kind;
        }
    }

    /// <summary>WinUI 3、UWP 的哪一種（含量不了的、帶原因的那幾種），或 null（分不出來：維持 <see cref="WinUiDialect"/>）。</summary>
    private static string? WinUiKind(string fullRoot, string dir)
    {
        bool Inside(string d) => string.Equals(d, fullRoot, StringComparison.OrdinalIgnoreCase)
            || d.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        try
        {
            if (NearestProject(fullRoot, dir) is not { } project) return null;

            if (Probe(fullRoot, project) != Reach.Safe) return null;
            var text = File.ReadAllText(project);
            if (text.Contains("Uno.Sdk", StringComparison.OrdinalIgnoreCase)) return null;
            if (HasWinUi3Marker(text)) return WinUi3Dialect;
            if (HasUwpMarker(text)) return UwpDialectOf(fullRoot, project, text);
            if (text.Contains("<UseWPF>true</UseWPF>", StringComparison.OrdinalIgnoreCase)) return null;
            // MSBuild 自動匯入**最近的**一份 Directory.Build.props（XamlKeys 規則 84）；只在掃描根底下找
            for (var d = Path.GetDirectoryName(project); d is not null && Inside(d); d = Path.GetDirectoryName(d))
            {
                var props = Path.Combine(d, "Directory.Build.props");
                var reach = Probe(fullRoot, props);
                if (reach == Reach.Missing) continue;
                if (reach == Reach.Link) return null;
                var p = File.ReadAllText(props);
                if (p.Contains("Uno.Sdk", StringComparison.OrdinalIgnoreCase)) return null;
                if (HasWinUi3Marker(p)) return WinUi3Dialect;
                return HasUwpMarker(p) ? UwpDialectOf(fullRoot, project, text) : null;
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// 傳統 UWP 專案（<c>&lt;TargetPlatformIdentifier&gt;UAP</c>）或 .NET 的 UWP（<c>&lt;UseUwp&gt;true</c>）：畫字的是 Windows.UI.Xaml。
    /// </summary>
    private static bool HasUwpMarker(string text) =>
        text.Contains("<TargetPlatformIdentifier>UAP</TargetPlatformIdentifier>", StringComparison.OrdinalIgnoreCase)
        || text.Contains("<UseUwp>true</UseUwp>", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// UWP 專案用哪一套樣式。看專案的 App.xaml（ApplicationDefinition，預設是專案資料夾裡的 App.xaml）：
    /// <list type="bullet">
    /// <item>合併了 WinUI 2 的 <c>XamlControlsResources</c> → 照專案參考的 Microsoft.UI.Xaml 版本：2.7、2.8 量過，其他的量不了。
    ///   執行期用的是機器上那一版（2.7、2.8）的框架套件，所以只看前兩段版本號。</item>
    /// <item>沒有 XamlControlsResources、也沒參考 Microsoft.UI.Xaml → 系統樣式。</item>
    /// <item>參考了 Microsoft.UI.Xaml 但 App.xaml 沒寫 XamlControlsResources → 量不了：可能在程式碼裡合併
    ///   （照系統樣式量的話 Button 少算 4 px，錯在「裝得下」那一邊）。</item>
    /// <item>找不到 App.xaml（類別庫：不知道被哪個 App 用）、<c>ControlsResourcesVersion</c> 不是 Version2 → 量不了。</item>
    /// </list>
    /// 量不了的回傳帶原因的方言名，它不是任何一趟的方言，所以照樣點名、不分析。
    /// </summary>
    internal static string UwpDialectOf(string fullRoot, string project, string projectText)
    {
        // ⚠ 專案檔、App.xaml、packages.config 都是被掃的 repo 的檔案（可能是陌生人的 PR）：
        //   一律用 SafeXml 讀（不用正規式掃文字），App.xaml 的路徑只接受掃描根底下的相對路徑
        //   —— 絕對路徑、UNC（\\server\share 會讓 Windows 送出 NTLM 認證）、往上跳出去的、連結，都不碰檔案系統。
        var projectDir = Path.GetDirectoryName(project)!;
        XDocument? proj;
        try { proj = SafeXml.Load(project); }
        catch (Exception) { proj = null; }

        var appRel = proj?.Descendants().FirstOrDefault(e => e.Name.LocalName == "ApplicationDefinition")
            ?.Attribute("Include")?.Value ?? "App.xaml";
        var appPath = InsideRoot(fullRoot, projectDir, appRel);
        if (appPath is null) return "UWP (App.xaml is outside the scanned folder: styles unknown)";
        var appReach = Probe(fullRoot, appPath);
        if (appReach == Reach.Link) return "UWP (App.xaml is reached through a link: styles unknown)";
        var version = proj is null ? "?" : WinUi2Version(fullRoot, projectDir, proj);
        if (appReach == Reach.Missing) return "UWP (no App.xaml next to the project: styles unknown)";

        XDocument app;
        try { app = SafeXml.Load(appPath); }
        catch (Exception) { return "UWP (App.xaml does not parse: styles unknown)"; }
        var xcr = app.Descendants().FirstOrDefault(e => e.Name.LocalName == "XamlControlsResources"
            && e.Name.NamespaceName == "using:Microsoft.UI.Xaml.Controls");
        if (xcr is null)
            return version is null
                ? UwpSystemDialect
                : "UWP (references Microsoft.UI.Xaml but App.xaml merges no XamlControlsResources: styles unknown)";
        // 屬性值不原樣放進方言名：方言名會印到主控台與 CI 的紀錄裡
        if ((string?)xcr.Attribute("ControlsResourcesVersion") is { } crv && crv != "Version2")
            return crv == "Version1"
                ? "UWP + WinUI 2 (ControlsResourcesVersion=Version1: not measured)"
                : "UWP + WinUI 2 (ControlsResourcesVersion is not Version2: not measured)";
        return version switch
        {
            null or "?" => "UWP + WinUI 2 (version not readable from the project: not measured)",
            "2.7" => UwpWinUi27Dialect,
            "2.8" => UwpWinUi28Dialect,
            _ => $"UWP + WinUI {version} (not measured)",   // version 只會是「數字.數字」（Two）
        };
    }

    /// <summary>
    /// <paramref name="rel"/> 接在 <paramref name="dir"/> 後面、正規化之後還在掃描根底下 → 完整路徑；否則 null。
    /// 絕對路徑、UNC、裝置路徑（<c>\\?\</c>）、磁碟代號開頭的一律 null，連 Path.GetFullPath 都不讓它碰。
    /// </summary>
    private static string? InsideRoot(string fullRoot, string dir, string rel)
    {
        rel = rel.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (rel.Length == 0 || Path.IsPathRooted(rel) || rel.Contains(':') || rel.Contains('$')) return null;
        string full;
        try { full = Path.GetFullPath(Path.Combine(dir, rel)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return full.StartsWith(fullRoot + Path.DirectorySeparatorChar, cmp) ? full : null;
    }

    /// <summary>
    /// 從被掃的 repo 讀專案相關的檔之前先問這個（**取代 File.Exists**）：路徑在掃描根底下，而且**從根往下每一層**
    /// （含檔案本身）都不是符號連結或 reparse point。字面上的路徑在根底下不代表實體在根底下：repo 裡一個指向外面的連結
    /// （指向 UNC 會讓 Windows 送出 NTLM 認證、指向 FIFO 會讓 CI 卡到逾時）就繞過了 <see cref="InsideRoot"/>。
    /// ⚠ 每一層都先看 LinkTarget 與屬性（都不跟著連結走），確定不是連結才往下一層；File.Exists 會跟著連結走，
    ///   所以不能先呼叫它 —— 這裡自己回報「不存在」。跟列舉 XAML 時的 <see cref="IsLink"/> 同一個取捨：連結底下的真檔案會讀不到。
    /// </summary>
    private static Reach Probe(string fullRoot, string path)
    {
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(fullRoot + Path.DirectorySeparatorChar, cmp)) return Reach.Link;
        var current = fullRoot;
        var parts = path[(fullRoot.Length + 1)..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            try
            {
                var info = new FileInfo(current);
                if (info.LinkTarget is not null) return Reach.Link;
                var attrs = info.Attributes;   // 不存在時是 -1（取值不丟例外）
                if ((int)attrs == -1) return Reach.Missing;
                if (attrs.HasFlag(FileAttributes.ReparsePoint)) return Reach.Link;
                var isDir = attrs.HasFlag(FileAttributes.Directory);
                if (i < parts.Length - 1 ? !isDir : isDir) return Reach.Missing;   // 中間要是資料夾、最後要是檔案
            }
            catch (FileNotFoundException) { return Reach.Missing; }
            catch (DirectoryNotFoundException) { return Reach.Missing; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Reach.Link; }
        }
        return Reach.Safe;
    }

    private enum Reach { Safe, Missing, Link }

    /// <summary>
    /// 專案參考的 Microsoft.UI.Xaml（WinUI 2）的前兩段版本號：PackageReference 的 Version（屬性或子元素）、
    /// 中央套件管理的 Directory.Packages.props、舊式的 packages.config。沒參考 → null；參考了但讀不出版本（寫成 MSBuild 屬性 <c>$(…)</c>）→ "?"。
    /// 回傳值只會是 null、"?" 或「數字.數字」。
    /// </summary>
    private static string? WinUi2Version(string fullRoot, string projectDir, XDocument project)
    {
        const string Id = "Microsoft.UI.Xaml";
        static bool IsId(XElement e, string attr) =>
            string.Equals(((string?)e.Attribute(attr))?.Trim(), Id, StringComparison.OrdinalIgnoreCase);
        static string? Two(string? v)
        {
            if (v is null) return null;
            var parts = v.Trim().TrimStart('[').Split('.');
            return parts.Length >= 2 && parts[0].Length is > 0 and <= 4 && parts[1].Length is > 0 and <= 4
                && parts[0].All(char.IsAsciiDigit) && parts[1].All(char.IsAsciiDigit)
                ? $"{parts[0]}.{parts[1]}" : "?";
        }

        var references = false;
        foreach (var pr in project.Descendants().Where(e => e.Name.LocalName == "PackageReference" && IsId(e, "Include")))
        {
            references = true;
            var v = (string?)pr.Attribute("Version")
                    ?? pr.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value;
            if (v is not null) return Two(v);
        }
        var config = Path.Combine(projectDir, "packages.config");
        if (Probe(fullRoot, config) == Reach.Safe)
        {
            try
            {
                var pc = SafeXml.Load(config).Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == "package" && IsId(e, "id"));
                if (pc is not null) return Two((string?)pc.Attribute("version"));
            }
            catch (Exception) { if (references) return "?"; }
        }
        if (!references) return null;
        // 中央套件管理：最近的一份 Directory.Packages.props（只在掃描根底下找）
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        for (var d = projectDir; d is not null && (string.Equals(d, fullRoot, cmp) || d.StartsWith(fullRoot + Path.DirectorySeparatorChar, cmp));
             d = Path.GetDirectoryName(d))
        {
            var cpm = Path.Combine(d, "Directory.Packages.props");
            var reach = Probe(fullRoot, cpm);
            if (reach == Reach.Missing) continue;
            if (reach == Reach.Link) return "?";
            try
            {
                var pv = SafeXml.Load(cpm).Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == "PackageVersion" && IsId(e, "Include"));
                return pv is null ? "?" : Two((string?)pv.Attribute("Version"));
            }
            catch (Exception) { return "?"; }
        }
        return "?";
    }

    private static bool HasWinUi3Marker(string text) =>
        text.Contains("Microsoft.WindowsAppSDK", StringComparison.OrdinalIgnoreCase)
        || text.Contains("<UseWinUI>true</UseWinUI>", StringComparison.OrdinalIgnoreCase)
        || text.Contains("<UseWinUI Condition=", StringComparison.OrdinalIgnoreCase) && text.Contains(">true</UseWinUI>", StringComparison.OrdinalIgnoreCase);

    private static (string? Dialect, bool Marked) DialectOf(XElement root)
    {
        // ⚠ 根元素**自己**的命名空間不一定說得出這個檔屬於哪個框架。
        //   <cont:BaseWindow xmlns="https://github.com/avaloniaui" xmlns:cont="clr-namespace:…">
        //   的根元素住在 clr-namespace: 那個命名空間裡，所以 ForeignDialects 的記號一個都不中 →
        //   判成 WPF，而且因為掃到 clr-namespace: 還被標上記號；有記號就不進
        //   ResolveAmbiguousDialects，所以鄰居全是 Avalonia 也救不回來。
        //   宣告的預設命名空間才是「這個檔裡沒有前綴的元素屬於哪個框架」。
        // ⚠ 這兩道一定要排在下面那個 using:／clr-namespace: 的啟發法**前面**：排在後面的話，
        //   一個宣告 avaloniaui 又帶 using: 前綴的檔會先被判成 WinUI/UWP（XamlA11y 的語料上
        //   imageglass 63 個檔裡有 41 個就是這樣）。順序是修法的一部分，不是順手整理。
        if (ForeignDialectOf(root.Name.NamespaceName) is { } own) return (own, true);
        if (ForeignDialectOf(root.GetDefaultNamespace().NamespaceName) is { } declared) return (declared, true);

        var sawUsing = false;
        var sawClr = false;
        foreach (var el in root.DescendantsAndSelf())
        {
            foreach (var a in el.Attributes())
            {
                if (!a.IsNamespaceDeclaration) continue;
                if (a.Value.StartsWith("using:", StringComparison.Ordinal)) sawUsing = true;
                else if (a.Value.StartsWith("clr-namespace:", StringComparison.Ordinal)) sawClr = true;
            }
        }

        if (sawUsing && !sawClr) return (WinUiDialect, true);
        return (null, sawClr);
    }

    /// <summary>一個命名空間 URI 說得出哪個方言嗎（說不出 = null，也就是 WPF 或 WinUI —— 那兩個共用同一個 URI）。</summary>
    private static string? ForeignDialectOf(string ns)
    {
        foreach (var (marker, name) in ForeignDialects)
            if (ns.Contains(marker, StringComparison.OrdinalIgnoreCase)) return name;
        return null;
    }

    /// <summary>
    /// 沒有記號的檔案（只用預設命名空間的小頁面或資源字典）：往上找最近一個「底下有帶記號的檔案」
    /// 的目錄，跟那裡的多數一樣。整個掃描範圍都沒有記號時當成 WPF。
    /// </summary>
    private static void ResolveAmbiguousDialects(List<string> rels, string?[] dialects, bool[] marked)
    {
        var votes = new Dictionary<string, (int Wpf, int Foreign, string? Dialect)>(StringComparer.Ordinal);

        for (var i = 0; i < rels.Count; i++)
        {
            if (!marked[i]) continue;
            for (var dir = DirOf(rels[i]); ; dir = ParentDir(dir))
            {
                var v = votes.GetValueOrDefault(dir);
                votes[dir] = dialects[i] is null
                    ? (v.Wpf + 1, v.Foreign, v.Dialect)
                    : (v.Wpf, v.Foreign + 1, v.Dialect ?? dialects[i]);
                if (dir.Length == 0) break;
            }
        }

        for (var i = 0; i < rels.Count; i++)
        {
            if (marked[i]) continue;
            for (var dir = DirOf(rels[i]); ; dir = ParentDir(dir))
            {
                if (votes.TryGetValue(dir, out var v) && v.Wpf + v.Foreign > 0)
                {
                    if (v.Foreign > v.Wpf) dialects[i] = v.Dialect;
                    break;
                }
                if (dir.Length == 0) break;
            }
        }
    }

    private static string ParentDir(string dir)
    {
        if (dir.Length == 0) return "";
        var slash = dir.LastIndexOf('/', dir.Length - 2);
        return slash < 0 ? "" : dir[..(slash + 1)];
    }

    // ───────────────────────── 外部佈景 ─────────────────────────

    /// <summary>
    /// 這個檔案合併進來的**專案外**資源字典。
    ///
    /// ⚠ MaterialDesign、wpfui、HandyControl、MahApps 這類佈景會把 Button、ComboBox… 整個重畫
    ///   （MaterialDesign 的 Button 內距是 32 不是 4），而且樣式定義在別的組件裡，我們看不到。
    ///   專案套了它們之後，內建的 Aero2 內距表對標準控制項不再成立。
    /// </summary>
    private static IEnumerable<ThemeRef> ExternalThemesIn(XElement root, List<string> scannedRels)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var merged in root.Descendants().Where(e => e.Name.LocalName.EndsWith(".MergedDictionaries", StringComparison.Ordinal)))
        {
            foreach (var entry in merged.Elements())
            {
                string? name = null;
                string? packUri = null;

                if (entry.Name.LocalName == "ResourceDictionary" && ChromeTable.IsWpf(entry))
                {
                    if (entry.Attribute("Source")?.Value is { } source)
                    {
                        name = ExternalAssemblyOf(source, scannedRels);
                        packUri = source;
                    }
                }
                else
                {
                    // <ui:ThemesDictionary/>、<materialDesign:BundledTheme/>：第三方的字典型別
                    var ns = entry.Name.NamespaceName;
                    if (ns.StartsWith("clr-namespace:", StringComparison.Ordinal))
                    {
                        var marker = ns.IndexOf(";assembly=", StringComparison.Ordinal);
                        if (marker >= 0) name = ns[(marker + ";assembly=".Length)..].Trim();
                        // 沒有 assembly= 的是專案自己的型別，看得到，不算外部
                    }
                    else if (!ChromeTable.IsWpfNamespace(ns))
                    {
                        name = entry.GetPrefixOfNamespace(entry.Name.Namespace) is { Length: > 0 } prefix
                            ? $"{prefix}:{entry.Name.LocalName}"
                            : entry.Name.LocalName;
                    }
                }

                // 同一個組件合併好幾個字典時，每個都記（MaterialDesign 的 2／3 差在哪一個 Defaults 檔）
                if (!string.IsNullOrEmpty(name) && seen.Add(name + "|" + packUri))
                    yield return new ThemeRef(name, packUri, ChromeTable.IsWpfNamespace(entry.Name.NamespaceName) ? null : entry.Name.NamespaceName);
            }
        }
    }

    /// <summary>
    /// <c>pack://application:,,,/Asm;component/Themes/X.xaml</c> 指向的組件名；指向專案自己的檔案時回 null。
    /// 判斷「是不是自己的」不靠組件名（靜態不知道專案的組件名），靠那條路徑在掃描範圍裡找不找得到。
    /// </summary>
    private static string? ExternalAssemblyOf(string source, List<string> scannedRels)
    {
        var marker = source.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return null;   // 相對路徑：專案自己的檔案

        var path = source[(marker + ";component/".Length)..].Replace('\\', '/').TrimStart('/');
        if (scannedRels.Any(r => r.EndsWith(path, StringComparison.OrdinalIgnoreCase)
                                 && (r.Length == path.Length || r[r.Length - path.Length - 1] == '/')))
            return null;

        var head = source[..marker];
        var slash = head.LastIndexOf('/');
        var assembly = slash >= 0 ? head[(slash + 1)..] : head;
        return assembly.Length > 0 ? assembly : null;
    }

    /// <summary>
    /// 佈景影響的範圍。寫在 App.xaml 或共用資源字典裡的：最近一個 App.xaml 所在目錄底下的全部
    /// （找不到 App.xaml 就是整個掃描範圍）。寫在單一視窗／控制項自己的 Resources 裡的：只有那個檔案。
    /// </summary>
    private static List<ThemeUse> ScopeThemes(
        List<(int File, ThemeRef Theme, bool AppWide)> declarations, List<string> rels, List<string> appDirs)
    {
        var result = new List<ThemeUse>();
        foreach (var (file, reference, appWide) in declarations)
        {
            var theme = reference.Name;
            var declaredIn = rels[file];
            string scope;

            if (!appWide) scope = declaredIn;
            else
            {
                scope = "";
                foreach (var dir in appDirs)
                    if (declaredIn.StartsWith(dir, StringComparison.Ordinal) && dir.Length > scope.Length) scope = dir;
            }

            if (!result.Any(t => t.Theme == theme && t.Scope == scope && t.Source == reference.Source))
                result.Add(new ThemeUse(theme, declaredIn, scope) { Source = reference.Source, Namespace = reference.Namespace });
        }
        return result;
    }

    private static bool Applies(ThemeUse t, string rel)
    {
        var isFileScope = t.Scope.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
        return isFileScope ? t.Scope == rel : rel.StartsWith(t.Scope, StringComparison.Ordinal);
    }

    private readonly Dictionary<string, ThemeProfile?> _profiles = new(StringComparer.Ordinal);

    /// <summary>
    /// 套在這個檔案上的佈景都屬於同一個量過的佈景、而且版本相符時，回傳那份量測；否則 null（不知道）。
    /// ⚠ 範圍裡只要有一個沒量過的佈景（NETworkManager 的 Dragablz），就不知道它改了哪些控制項 —— 整個不用。
    /// </summary>
    private ThemeProfile? ProfileFor(string rel, List<ThemeUse> themes)
    {
        if (_profiles.TryGetValue(rel, out var cached)) return cached;
        var uses = themes.Where(t => Applies(t, rel)).ToList();
        ThemeProfile? result = null;
        if (uses.Count > 0 && uses.All(u => u.Profile is not null) && uses.Select(u => u.Profile).Distinct().Count() == 1)
            result = ThemeProfiles.Builtin().FirstOrDefault(p => p.Id == uses[0].Profile);
        _profiles[rel] = result;
        return result;
    }

    /// <summary>
    /// 每個佈景用法對到哪份量測（同一個範圍裡的用法一起看：MaterialDesign 要合併了 2 或 3 的 Defaults 檔才知道是哪一份）。
    /// 版本從專案檔讀（PackageReference、Directory.Packages.props、packages.config），major.minor 要跟量的一樣。
    /// </summary>
    private static void AssignProfiles(List<ThemeUse> themes, string root)
    {
        var versions = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> VersionsOf(string package) =>
            versions.TryGetValue(package, out var v) ? v : versions[package] = PackageVersions(root, package);

        foreach (var scope in themes.GroupBy(t => t.Scope))
        {
            foreach (var use in scope)
            {
                var candidates = ThemeProfiles.Builtin().Where(p => p.Covers(use.Theme, use.Namespace)).ToList();
                if (candidates.Count == 0) { use.ProfileNote = "not measured"; continue; }

                // 同一個範圍裡要合併了指定的字典（MaterialDesign2.Defaults.xaml／MaterialDesign3.Defaults.xaml）
                candidates = candidates.Where(p => p.Requires is null || scope.Any(u =>
                    u.Source?.EndsWith("/" + p.Requires, StringComparison.OrdinalIgnoreCase) == true)).ToList();
                if (candidates.Count != 1)
                {
                    use.ProfileNote = candidates.Count == 0
                        ? "measured only with " + string.Join(" or ", ThemeProfiles.Builtin().Where(p => p.Covers(use.Theme, use.Namespace)).Select(p => p.Requires ?? p.Id).Distinct()) + " merged"
                        : "more than one measured variant could apply";
                    continue;
                }

                var profile = candidates[0];
                var found = VersionsOf(profile.Package);
                if (found.Count == 0) { use.ProfileNote = $"no reference to the {profile.Package} package found in the project files; measured with {profile.Version}"; continue; }
                if (found.Any(v => ThemeProfile.MajorMinorOf(v) != profile.MajorMinor))
                {
                    use.ProfileNote = $"the project references {profile.Package} {string.Join(", ", found.Order())}; measured with {profile.Version}";
                    continue;
                }
                use.Profile = profile.Id;
            }
        }

        // 同一個範圍裡有沒量過的佈景：那個範圍的量測都不用（不知道另一個佈景改了哪些控制項）
        foreach (var scope in themes.GroupBy(t => t.Scope))
            if (scope.FirstOrDefault(u => u.Profile is null) is { } other)
                foreach (var use in scope.Where(u => u.Profile is not null))
                {
                    use.ProfileNote = $"measured, but not used: '{other.Theme}' in the same scope is not";
                    use.Profile = null;
                }
    }

    /// <summary>專案檔裡寫的某個套件的版本（PackageReference／PackageVersion 的 Version、packages.config 的 version）。</summary>
    internal static HashSet<string> PackageVersions(string root, string package)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        try
        {
            // 跟掃 XAML 一樣剪掉 bin、obj、node_modules、點開頭的目錄
            foreach (var ext in (ReadOnlySpan<string>)[".csproj", ".vbproj", ".props", ".targets", ".config"])
                files.AddRange(EnumerateFiltered(root, ext, [])
                    .Where(f => ext != ".config" || Path.GetFileName(f).Equals("packages.config", StringComparison.OrdinalIgnoreCase)));
            // 中央套件管理的檔案常在上層目錄
            for (var dir = Directory.GetParent(Path.GetFullPath(root)); dir is not null && files.Count < 10_000; dir = dir.Parent)
                foreach (var name in (ReadOnlySpan<string>)["Directory.Packages.props", "Directory.Build.props"])
                    // ⚠ 上層目錄的 props 是 PR 的檔（掃描根常是 checkout 的子資料夾）：是連結就不跟（2026-12-25 稽核 F37）。
                    //   跟 Probe 同一個取捨：先問連結、再問存在（File.Exists 跟著連結走，指向 UNC 就在那一刻送出認證）
                    if (PathLinks.IsPlainFile(Path.Combine(dir.FullName, name))) files.Add(Path.Combine(dir.FullName, name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        foreach (var file in files.Distinct())
        {
            XDocument doc;
            try { doc = SafeXml.Load(file); }
            catch (Exception) { continue; }
            foreach (var el in doc.Descendants())
            {
                var id = (string?)el.Attribute("Include") ?? (string?)el.Attribute("Update") ?? (string?)el.Attribute("id");
                if (!string.Equals(id?.Trim(), package, StringComparison.OrdinalIgnoreCase)) continue;
                var version = (string?)el.Attribute("Version") ?? (string?)el.Attribute("VersionOverride") ?? (string?)el.Attribute("version")
                              ?? el.Elements().FirstOrDefault(c => c.Name.LocalName == "Version")?.Value;
                if (string.IsNullOrWhiteSpace(version)) continue;   // 版本寫在中央套件管理檔：那邊的 PackageVersion 會被讀到
                found.Add(version.Trim().Trim('[', ']', '(', ')'));
            }
        }
        return found;
    }

    private static string? ThemeFor(string rel, List<ThemeUse> themes)
    {
        foreach (var t in themes)
        {
            var isFileScope = t.Scope.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase);
            if (isFileScope ? t.Scope == rel : rel.StartsWith(t.Scope, StringComparison.Ordinal))
                return t.Theme;
        }
        return null;
    }

    // ───────────────────────── XAML 字串字典 ─────────────────────────

    private static readonly XName XKey = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");

    /// <summary>
    /// 資源字典裡的 <c>&lt;sys:String x:Key="K"&gt;V&lt;/sys:String&gt;</c>。
    ///
    /// ⚠ 這是 WPF 專案最常見的在地化寫法（配 <c>{DynamicResource K}</c>，執行期可以換語言）。
    ///   語料實測：Playnite 1,038 處、ScreenToGif 1,540 處；<c>{x:Static}</c> 加 .resx 的全語料只有 33 處。
    ///   第一版只認後者，等於把真實專案的在地化字串幾乎全部當成「綁資料」略過。
    /// </summary>
    private static Dictionary<string, string>? ReadStringTable(XElement root)
    {
        if (root.Name.LocalName != "ResourceDictionary") return null;

        Dictionary<string, string>? table = null;
        foreach (var el in root.Elements())
        {
            if (el.Name.LocalName != "String" || el.HasElements) continue;
            if (el.Attribute(XKey)?.Value is not { Length: > 0 } key) continue;

            (table ??= new Dictionary<string, string>(StringComparer.Ordinal))[key] = TextRules.ElementText(el);
        }
        return table;
    }

    /// <summary>
    /// 字串字典的文化，從檔名判斷：<c>StringResources.de.xaml</c> → de；<c>de_DE.xaml</c> → de-DE；
    /// <c>LocSource.xaml</c> → 中性。
    /// </summary>
    internal static string CultureOfDictionary(string file)
    {
        var fromSuffix = ResxReader.CultureOf(file);
        if (fromSuffix != ResxReader.NeutralCulture) return fromSuffix;

        var name = Path.GetFileNameWithoutExtension(file).Replace('_', '-');
        if (name.Length is < 2 or > 12 || !name.Contains('-', StringComparison.Ordinal) && name.Length > 3)
            return ResxReader.NeutralCulture;

        try
        {
            return System.Globalization.CultureInfo.GetCultureInfo(name, predefinedOnly: true).Name;
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            // sr_SP 這種 .NET 不認得的舊代碼：當成一個語言，不要當成來源語言（見 ResxReader.LooksLikeCultureTag）
            return ResxReader.LooksLikeCultureTag(name) ? name : ResxReader.NeutralCulture;
        }
    }

    private static List<CultureStrings> MergeStringTables(
        List<(string Rel, string Culture, Dictionary<string, string> Values)> tables)
    {
        var result = new List<CultureStrings>();
        foreach (var group in tables.GroupBy(t => t.Culture, StringComparer.OrdinalIgnoreCase))
        {
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            var origins = new Dictionary<string, (string File, int Line)>(StringComparer.Ordinal);
            foreach (var t in group)
                foreach (var (k, v) in t.Values)
                    if (merged.TryAdd(k, v)) origins[k] = (t.Rel, 0);   // 字串字典讀的時候沒記行號：只指得出檔案
            result.Add(new CultureStrings(group.Key, merged, string.Join(", ", group.Select(t => t.Rel).Take(3))) { Origins = origins });
        }
        return result;
    }

    /// <summary>
    /// 來源語言的字串（量「目前有多寬」用）。有中性的字典就用它；沒有的話（ScreenToGif 的基底是
    /// <c>StringResources.en.xaml</c>）退到 en／en-US；再沒有就不知道。
    /// </summary>
    private static Dictionary<string, string> SourceStrings(List<CultureStrings> strings)
    {
        var source = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var culture in (ReadOnlySpan<string>)[ResxReader.NeutralCulture, "en", "en-US", "en-GB"])
            foreach (var table in strings.Where(s => s.Culture.Equals(culture, StringComparison.OrdinalIgnoreCase)))
                foreach (var (k, v) in table.Values)
                    source.TryAdd(k, v);
        return source;
    }

    // ───────────────────────── 檔案列舉 ─────────────────────────

    /// <summary>
    /// 預設排除。⚠ 點開頭的目錄一定要排除 ——
    /// .claude/worktrees 裡是同一個專案的副本，不排除會重複計算好幾倍（M0 實查踩到）。
    /// </summary>
    public IEnumerable<string> EnumerateXaml(string root) =>
        EnumerateFiltered(root, XamlExtensions, _options.ExcludeGlobs);

    /// <summary>
    /// XAML 檔的兩種副檔名。
    ///
    /// ⚠ **<c>.axaml</c> 是 Avalonia 的慣用副檔名**（它的範本產生的就是這個），而這支工具只讀 WPF ——
    ///   所以收它不是為了分析，是為了**看得見**。只收 <c>.xaml</c> 的時候，一個真正的 Avalonia 專案
    ///   在這支工具眼裡是「0 個 XAML 檔」，而那句話跟「掃描根目錄打錯了」長得一模一樣。
    ///   收進來之後它們走既有的 <see cref="DialectOf"/> 那條路：不分析、點名、整份都是這樣就 exit 3 ——
    ///   使用者看到的是「這 12 個檔是 Avalonia，我只讀 WPF」，那是一句可以行動的話。
    ///   **憲法第 2 條要分開的兩件事裡，「工具沒看到」也包括「工具沒去找」。**
    ///
    /// ⚠ 這個改動是純粒的「多收一種副檔名」：没有 <c>.axaml</c> 的專案，掃到的檔案清單逐位元相同，
    ///   因此 WPF 專案的結果不可能變。測試醬著這一點（<c>Adding_the_avalonia_extension_does_not_change_a_wpf_project</c>），
    ///   示範專案的五支把關腸本與全套測試也没有一條變動。
    ///   ⚠ **没有拿公開語料跑過**（語料不在 repo 裡）—— 上面那句是從改動的形狀推的，不是量的。
    /// </summary>
    internal static readonly string[] XamlExtensions = [".xaml", ".axaml"];

    /// <summary>
    /// 列舉指定副檔名的檔案，套用預設排除。
    ///
    /// ⚠ 兩個都是真的踩過才知道的：
    ///
    /// 1. **比對的是「相對於 root 的路徑」，不是完整路徑。**
    ///    用完整路徑比對時，只要掃描根目錄本身位在點開頭的資料夾底下
    ///    （<c>C:\Users\x\.config\app</c>），或路徑裡剛好有個叫 <c>bin</c> 的目錄
    ///    （<c>D:\bin\myproject</c>），**所有檔案都會被排除** ——
    ///    然後吐 exit 3 說「找不到任何文字位置」，完全不解釋為什麼。
    ///
    /// 2. **副檔名用不分大小寫比對，不用 <c>*.xaml</c> 這種萬用字元。**
    ///    <c>Directory.EnumerateFiles(root, "*.xaml")</c> 在 Windows 會配到 <c>.XAML</c>，
    ///    在 Linux 不會（檔案系統區分大小寫）。
    ///    結果是同一個專案在 CI 上掃到的檔案比本機少，而且是**靜默的** ——
    ///    CI 看起來比本機乾淨，那正是謊報健康。
    /// </summary>
    internal static IEnumerable<string> EnumerateFiltered(
        string root, string extension, IReadOnlyList<string> excludeGlobs, Action<string>? onUnreadableDirectory = null)
        => EnumerateFiltered(root, [extension], excludeGlobs, onUnreadableDirectory);

    /// <summary>
    /// 同上，一次收好幾種副檔名。⚠ **不要改成「每種副檔名各走一趟」** —— 排序是在最後一次做的
    /// （見函式尾端的理由），分兩趟再接起來會得到兩段各自排好的清單，而「同名定義取第一個」
    /// 這類規則跟著順序走。走一趟、最後一起排，順序才跟只有一種副檔名時一致。
    /// </summary>
    internal static IEnumerable<string> EnumerateFiltered(
        string root, IReadOnlyList<string> extensions, IReadOnlyList<string> excludeGlobs,
        Action<string>? onUnreadableDirectory = null, Action<string>? onDirectoryEntered = null)
    {
        // ⚠ 目錄剪枝，不要「列舉全部再過濾」。被排除的目錄根本不進去 ——
        //   一個帶 node_modules 的 repo 可能有十幾萬個檔案，而我們要找的只有幾十個 XAML。
        var stack = new Stack<string>();
        stack.Push(root);

        // ⚠ 兩道防線擋住無限遞迴。工具跑在 CI 上、掃的是任意 repo ——
        //   一個 `ln -s .. loop` 就能讓建置掛死，而那不需要任何惡意，手滑就會有。
        //   (1) 不進符號連結與 reparse point（junction）
        //   (2) 記錄走過的真實路徑，擋住 (1) 漏掉的情形
        var visited = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        var found = new List<string>();

        while (stack.Count > 0)
        {
            var dir = stack.Pop();

            string[] subdirs;
            string[] files;
            try
            {
                if (!visited.Add(Path.GetFullPath(dir))) continue;
                onDirectoryEntered?.Invoke(dir);   // 只給測試用：確認被排除的資料夾真的沒進去
                subdirs = Directory.GetDirectories(dir);
                files = Directory.GetFiles(dir);
            }
            // 權限不足的目錄跳過，不要整個掃描失敗
            // ⚠ IOException 要一起接：斷線的網路磁碟、壞掉的 mount 點
            //   不該讓整個掃描失敗，只該跳過那一個目錄
            // ⚠ 跳過之前要先通知呼叫端（純資源入口把「目錄讀不到」記成不可信）——
            //   靜默跳過會讓掃描結果看起來比實際乾淨
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                onUnreadableDirectory?.Invoke(dir);
                continue;
            }

            foreach (var f in files)
            {
                // ⚠ 比的是整個副檔名，不是「結尾符合任一個」。兩種寫法在這兩個副檔名上答案相同
                //   （"x.axaml" 不以 ".xaml" 結尾），但結尾比對在以後加第三種時會默默出錯。
                //   不分大小寫的理由見檔頭第 2 點。
                var ext = Path.GetExtension(f);
                if (!extensions.Any(e => ext.Equals(e, StringComparison.OrdinalIgnoreCase))) continue;
                var rel = "/" + Path.GetRelativePath(root, f).Replace('\\', '/');
                if (excludeGlobs.Any(g => rel.Contains(g, StringComparison.OrdinalIgnoreCase))) continue;
                // ⚠ 檔案的符號連結也不跟（2026-12-24 稽核）。目錄的連結早就不進去，檔案的卻照讀：
                //   一個叫 Strings.resx、指向 repo 外面任何 XML 的連結，內容就會被印到 CI 的 log 上。
                //   只看 LinkTarget，不看 ReparsePoint：OneDrive 的雲端檔也帶 ReparsePoint，那是真的檔案。
                if (IsFileLink(f)) continue;
                found.Add(f);
            }

            foreach (var sub in subdirs)
            {
                var name = Path.GetFileName(sub);
                if (IsExcludedDirectory(name)) continue;
                // ⚠ --exclude 的資料夾不進去（2026-12-26 攻擊面分析第三階段：Usage、README 與 CLAUDE.md 都說「不進去」，
                //   程式卻照走、只是把檔案一個一個濾掉 —— 結果一樣，但多走一整棵樹，被排除的資料夾讀不到時 resources 還會因此 exit 3）。
                //   跟檔案的比對是同一件事：檔案的相對路徑是「/資料夾的相對路徑/」再接下去，所以片段出現在
                //   「/資料夾的相對路徑/」裡，底下每一個檔都會被濾掉 —— 剪掉這個資料夾，找到的檔逐一相同。
                //   片段跨在資料夾與檔名之間（"Old/Main"）時這裡比不到，照舊進去、由檔案那一道濾。
                var relDir = "/" + Path.GetRelativePath(root, sub).Replace('\\', '/') + "/";
                if (excludeGlobs.Any(g => relDir.Contains(g, StringComparison.OrdinalIgnoreCase))) continue;
                if (IsLink(sub)) continue;
                stack.Push(sub);
            }
        }

        // ⚠ 排序。檔案系統的列舉順序在 Windows 與 Linux 不一樣，而報告與 baseline 的內容
        //   不該隨機器而變（「同名定義取第一個」這類規則也會跟著順序走）。
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    /// <summary>
    /// 符號連結或 reparse point（Windows 的 junction）。
    ///
    /// ⚠ 不進去。理由不是安全而是**會掛死**：一個指向上層的連結就是無限遞迴，
    ///   而那在 repo 裡不需要任何惡意，手滑就會有。指向 <c>/</c> 的連結更糟 ——
    ///   不是迴圈，是把整個檔案系統掃一遍。
    /// ⚠ 代價：放在連結底下的真實原始碼會掃不到。這是刻意的取捨，
    ///   「漏掃一個不尋常的目錄」遠好過「CI 卡住直到逾時」。
    /// </summary>
    private static bool IsLink(string dir)
    {
        try
        {
            var info = new DirectoryInfo(dir);
            return info.LinkTarget is not null
                || info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (IOException) { return true; }                  // 讀不到屬性就不要進去
        catch (UnauthorizedAccessException) { return true; }
    }

    private static bool IsFileLink(string file)
    {
        try { return new FileInfo(file).LinkTarget is not null; }
        catch (IOException) { return true; }                  // 讀不到屬性就不要讀
        catch (UnauthorizedAccessException) { return true; }
    }

    /// <summary>
    /// 要跳過的目錄名。⚠ 比對的是**目錄名**而不是完整路徑（理由見 <see cref="EnumerateFiltered"/>）。
    /// </summary>
    private static bool IsExcludedDirectory(string name) =>
        // .claude/worktrees 裡是同一個專案的副本，不排除會重複計算好幾倍（M0 實查踩到）
        name.StartsWith('.')
        || name.Equals("bin", StringComparison.OrdinalIgnoreCase)
        || name.Equals("obj", StringComparison.OrdinalIgnoreCase)
        || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
        || name.Equals("packages", StringComparison.OrdinalIgnoreCase);

    // ───────────────────────── 文字位置 ─────────────────────────

    private ElementMeasurer? _measurer;

    private TextSite? TrySite(XElement el, string file)
    {
        var local = el.Name.LocalName;
        if (TextPropertyOf(local) is not { } property) return null;
        if (IsIgnorableNamespace(el.Name.NamespaceName)) return null;

        var (source, text, key) = ExtractText(el, property);
        if (text is null) return null;

        var sourceText = source == TextSource.Literal ? text
            : key is not null && _sourceStrings.TryGetValue(key, out var known) ? known : null;
        var localizable = source != TextSource.DataBound && BudgetAnalyzer.HasLetter(sourceText ?? text);

        var drawn = TextPropertyOf(local) is "Content" or "Header" && !local.EndsWith("TextBlock", StringComparison.Ordinal)
            ? DrawingTemplate(el, property) : null;
        var font = FontSpec.Read(_styles, el, _defaultFont, _options.DefaultFontSize, _language, drawn?.Font);
        var width = FinalWidth(el, font, localizable);

        // 換行與裁切是 TextBlock 自己的屬性，不會繼承。Run 的換行由它所在的 TextBlock 決定；
        // 其他控制項（Button Content="…"）內部產生的文字一律不換行。
        var textHost = local == "Run"
            ? el.Ancestors().FirstOrDefault(a => a.Name.LocalName.EndsWith("TextBlock", StringComparison.Ordinal))
            : local.EndsWith("TextBlock", StringComparison.Ordinal) || local.EndsWith("AccessText", StringComparison.Ordinal) ? el : null;

        var ignore = IgnoreReason(el);

        var wrap = textHost is null ? WrapMode.NoWrap : ParseWrap(_styles.Resolve(textHost, "TextWrapping", inheritable: false));
        var trim = textHost is null ? TrimMode.None : ParseTrim(_styles.Resolve(textHost, "TextTrimming", inheritable: false));

        // 可用高度：從文字所在的元素往上走（1.x 之前只看元素自己宣告的 Height／MaxHeight）。
        // ⚠ 只在真的會換行的位置算 —— 不換行的文字只排一行，高度上界對它沒有意義，
        //   而走一次祖先要解好幾個屬性，對每一個字串都走是白花時間。
        var heightBound = wrap == WrapMode.NoWrap
            ? HeightBound.None
            : _heights.Resolve(textHost ?? el);
        if (textHost is null && drawn is not null)
        {
            if (drawn.Value.Unknown is { } why)
            {
                // 擋路者不立刻放棄：上面根本沒有上界的話，答案仍然是「查不到上界」。
                // 只知道上界的也一樣不能用：字是一個讀不出來的範本畫的
                if (width.Status == WidthStatus.Known || width.UpperBoundPx is not null)
                    width = AvailableWidth.NotKnown(WidthStatus.Unmeasurable, why);
            }
            else
            {
                wrap = drawn.Value.Wrap;
                trim = drawn.Value.Trim;
            }
        }

        return new TextSite
        {
            File = file,
            Line = WidthResolver.LineOf(el),
            Element = local,
            Source = source,
            Text = text,
            ResourceKey = key,
            SourceText = sourceText,
            FontFamily = font.Family,
            FontSize = font.Size,
            FontWeight = font.Weight,
            FontStyle = font.Style,
            Language = font.Language,
            Wrap = wrap,
            // 控制項的字串內容（Button Content="…"）：樣式可能把它畫成大寫（MahApps）
            Casing = textHost is null && local != "Run" ? _styles.CasingOf(el) : TextCasing.AsIs,
            DisplayScales = font.Display ? _options.DisplayScales : null,
            Trim = trim,
            Height = heightBound.Px,
            HeightBound = heightBound,
            Width = width,
            SuppressedReason = ignore is { Length: > 0 } ? ignore : null,
            // 理由必填：空理由的 ignore 不生效，但要讓使用者知道它沒生效
            InvalidIgnore = ignore is { Length: 0 },
        };
    }

    /// <summary>
    /// 控制項的字串內容（Button Content="…"、TabItem Header="…"）由 ContentTemplate／HeaderTemplate 畫的時候，
    /// 字是範本裡的元素畫的，不是 ContentPresenter 自己產生的那個 TextBlock。
    ///
    /// ⚠ 回報 4（ZeroCel）：共用樣式裡的 <c>&lt;DataTemplate&gt;&lt;TextBlock Text="{Binding}" TextWrapping="Wrap"/&gt;</c>
    ///   讓翻譯變長的按鈕折成兩行，工具卻沒讀 ContentTemplate、照一行量 → 23 筆誤報。LayoutOracle --wrap 的「template:」案例：
    ///   換行寬度就是控制項內容區的寬度（跟 ContentPresenter 自己的 TextBlock 一樣），水平 StackPanel 裡沒有寬度的照樣不換行。
    /// 認得的只有「整個範本就是一個 TextBlock、Text 是 {Binding}」：字型、寬度跟沒有範本時一樣，換行與裁切照範本的。
    /// 其他範本（多了圖示、改了字型、Margin、綁別的屬性）畫出來多寬不知道 —— 以前照「沒有範本」量，錯在看起來裝得下那一邊。
    /// null = 沒有範本。
    /// </summary>
    private (WrapMode Wrap, TrimMode Trim, string? Unknown, IReadOnlyDictionary<string, Resolved>? Font)? DrawingTemplate(XElement el, string property)
    {
        if (property is not ("Content" or "Header") || WidthResolver.ColumnHeaderKey(el.Name.LocalName) is not null) return null;
        var templateProperty = property + "Template";
        var local = el.Name.LocalName;

        var selector = _styles.ResolveEx(el, templateProperty + "Selector", inheritable: false);
        if (selector.Kind != ResolveKind.NotSet)
            return (WrapMode.NoWrap, TrimMode.None, $"<{local}> draws its {property} through a {templateProperty}Selector", null);

        var (r, template) = _styles.DataTemplateOf(el, templateProperty);
        if (r.Kind == ResolveKind.NotSet) return null;
        if (template is null)
            return (WrapMode.NoWrap, TrimMode.None, $"<{local}> draws its {property} through a {templateProperty} this tool cannot read ({r.Why})", null);

        var name = template.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value is { } key ? $"'{key}'" : "an inline DataTemplate";
        string Unknown(string why) => $"<{local}> draws its {property} through {templateProperty} {name}, {why}";

        var children = template.Elements().Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal)).ToList();
        if (template.Elements().Any(e => e.Name.LocalName.Contains('.', StringComparison.Ordinal)))
            return (WrapMode.NoWrap, TrimMode.None, Unknown("which has its own resources or triggers"), null);
        if (children is not [{ } text] || text.Name.LocalName != "TextBlock" || !ChromeTable.IsWpf(text) || text.HasElements)
            return (WrapMode.NoWrap, TrimMode.None, Unknown("which is not a single TextBlock"), null);

        foreach (var attr in text.Attributes())
        {
            if (attr.IsNamespaceDeclaration) continue;
            var n = attr.Name.LocalName;
            if (n == "Text")
            {
                var v = attr.Value.Replace(" ", "", StringComparison.Ordinal);
                if (v is not ("{Binding}" or "{Binding.}" or "{BindingPath=.}"))
                    return (WrapMode.NoWrap, TrimMode.None, Unknown($"whose TextBlock shows Text=\"{attr.Value}\" instead of the {property} itself"), null);
                continue;
            }
            if (n is "TextWrapping" or "TextTrimming" or "TextAlignment" or "HorizontalAlignment" or "VerticalAlignment"
                or "Foreground" or "Background" or "Opacity" or "ToolTip" or "Name") continue;
            return (WrapMode.NoWrap, TrimMode.None, Unknown($"whose TextBlock sets {n}"), null);
        }
        if (text.Attribute("Text") is null)
            return (WrapMode.NoWrap, TrimMode.None, Unknown("whose TextBlock does not show the " + property), null);

        // 範本裡的 TextBlock 也吃隱含樣式，但只有 App 層級的（範本邊界擋住視窗、Grid 的；見 ApplicationImplicitSetter）。
        // ⚠ 回報 4 複驗：0.11.0 只要有樣式設了字型就擋 —— ZeroCel App.xaml 的全域 TextBlock 樣式寫死 FontFamily="Segoe UI"，
        //   32 處從量到變成擋住（解析度 −4.2 點）。寫死的字型照它量；讀不出來（綁定、動態資源、互相衝突）才擋。
        //   Margin、Padding、寬度另外要扣，這裡沒建模 → 擋。
        var file = el.Document?.Annotation<SourceFile>()?.Path ?? "";
        Resolved Own(string p) => text.Attribute(p) is { } a
            ? (a.Value.TrimStart().StartsWith('{') ? Resolved.Unknown($"{p} is set by markup") : Resolved.Of(a.Value))
            : _styles.ApplicationImplicitSetter("TextBlock", p, file);

        foreach (var styled in (ReadOnlySpan<string>)["Margin", "Padding", "Width", "MinWidth", "MaxWidth"])
            if (_styles.ApplicationImplicitSetter("TextBlock", styled, file).Kind != ResolveKind.NotSet)
                return (WrapMode.NoWrap, TrimMode.None, Unknown($"whose TextBlock gets {styled} from the application's implicit TextBlock Style"), null);

        var fontOf = new Dictionary<string, Resolved>(StringComparer.Ordinal);
        foreach (var p in (ReadOnlySpan<string>)["FontFamily", "FontSize", "FontWeight", "FontStyle", "FontStretch", "TextOptions.TextFormattingMode", "Typography.Kerning"])
        {
            var v = text.Attribute(p) is not null ? Resolved.NotSet : _styles.ApplicationImplicitSetter("TextBlock", p, file);
            if (v.IsUnreadable)
                return (WrapMode.NoWrap, TrimMode.None, Unknown($"whose TextBlock gets {p} from the application's implicit TextBlock Style, which is not statically readable ({v.Why})"), null);
            if (v.IsValue) fontOf[p] = v;
        }

        var wrapping = Own("TextWrapping");
        var trimming = Own("TextTrimming");
        if (wrapping.IsUnreadable || trimming.IsUnreadable)
            return (WrapMode.NoWrap, TrimMode.None, Unknown($"whose TextBlock's TextWrapping or TextTrimming is not statically readable"), null);

        return (ParseWrap(wrapping.Value), ParseTrim(trimming.Value), null, fontOf.Count > 0 ? fontOf : null);
    }

    /// <summary>
    /// 任何元素的 <c>ToolTip="…"</c>（或 <c>&lt;X.ToolTip&gt;純文字&lt;/X.ToolTip&gt;</c>）。
    ///
    /// ⚠ 0.7.0 之前工具根本不知道它們存在 —— 比「量不到」更糟，因為報告不會提到。
    /// WPF 把字串包進一個 ToolTip 控制項顯示：
    /// - 寬度：快顯跟著內容變寬、不裁切，所以沒宣告 <c>popupMaxWidth</c> 時是「查不到上界」（照樣計入、照樣做翻譯完整度）；
    ///   宣告了就是 popupMaxWidth 扣掉 ToolTip 的內距（LayoutOracle --popups 量的 14）。
    /// - 字型：**不是**擁有者的。WPF 實測：視窗設 Courier New 30，Button 的 ToolTip 是系統字型 12
    ///   （ToolTip 的預設樣式設了 SystemFonts.StatusFont）。專案的隱含 ToolTip 樣式設了字型就用它的。
    /// - 專案的隱含 ToolTip 樣式換了範本或內距：內距不知道 → 量不到。
    /// </summary>
    private TextSite? TryToolTipSite(XElement el, string file)
    {
        var local = el.Name.LocalName;
        if (local.Contains('.', StringComparison.Ordinal) || IsIgnorableNamespace(el.Name.NamespaceName)) return null;
        // ToolTip 元素自己、ToolTipService 之類的不是「某個元素的 ToolTip 屬性」
        if (local.EndsWith("ToolTip", StringComparison.Ordinal)) return null;

        var (source, text, key) = ExtractText(el, "ToolTip");
        if (text is null) return null;

        var sourceText = source == TextSource.Literal ? text
            : key is not null && _sourceStrings.TryGetValue(key, out var known) ? known : null;
        var localizable = source != TextSource.DataBound && BudgetAnalyzer.HasLetter(sourceText ?? text);

        // 字型在一個暫時掛上去的 <X.ToolTip><ToolTip/></X.ToolTip> 上讀：隱含 ToolTip 樣式照常生效，
        // 走到 .ToolTip 屬性元素就停（StyleIndex.ResolveEx），不會繼承到擁有者的字型
        var wpf = XNamespace.Get(WpfNamespace);
        var probe = new XElement(wpf + "ToolTip");
        var holder = new XElement(el.Name.Namespace + $"{local}.ToolTip", probe);
        el.Add(holder);
        FontSpec font;
        bool styled;
        try
        {
            font = FontSpec.Read(_styles, probe, _defaultFont, _options.DefaultFontSize, _language);
            styled = _styles.ImplicitStyleMaySetTemplate(probe, "ToolTip")
                     || _styles.ImplicitSetter(probe, "ToolTip", "Padding").Kind != ResolveKind.NotSet
                     || _styles.ImplicitSetter(probe, "ToolTip", "BorderThickness").Kind != ResolveKind.NotSet;
        }
        finally { holder.Remove(); }

        AvailableWidth width;
        if (_options.PopupMaxWidth is not { } max)
            width = AvailableWidth.NotKnown(WidthStatus.NoDeclaredLimit, "popup content (ToolTip); declare popupMaxWidth to check tooltips");
        else if (styled)
            width = AvailableWidth.NotKnown(WidthStatus.Unmeasurable, "the project's ToolTip style changes its template or padding");
        else
        {
            var tip = _chrome.Lookup(XName.Get("ToolTip", WpfNamespace), WidthResolver.ThemeOf(el));
            width = tip.Kind != ChromeKind.Control
                ? AvailableWidth.NotKnown(WidthStatus.Unmeasurable, $"the chrome of ToolTip is unknown ({tip.Why})")
                : new AvailableWidth(WidthStatus.Known, max - tip.Chrome, $"popupMaxWidth={max:G} (declared) on the ToolTip",
                    WidthResolver.LineOf(el), true, "popup content (ToolTip, popupMaxWidth)");
        }
        if (width.Status == WidthStatus.Known)
            width = FinalFont(width, font, localizable);

        var ignore = IgnoreReason(el);
        return new TextSite
        {
            File = file,
            Line = WidthResolver.LineOf(el),
            Element = "ToolTip",
            Source = source,
            Text = text,
            ResourceKey = key,
            SourceText = sourceText,
            FontFamily = font.Family,
            FontSize = font.Size,
            FontWeight = font.Weight,
            FontStyle = font.Style,
            Language = font.Language,
            DisplayScales = font.Display ? _options.DisplayScales : null,
            Width = width,
            SuppressedReason = ignore is { Length: > 0 } ? ignore : null,
            InvalidIgnore = ignore is { Length: 0 },
        };
    }

    private const string MahAppsNamespace = "http://metro.mahapps.com/winfx/xaml/controls";
    private const string MaterialDesignNamespace = "http://materialdesigninxaml.net/winfx/xaml/themes";
    private const string WpfUiNamespace = "http://schemas.lepo.co/wpfui/2022/xaml";

    /// <summary>
    /// 輸入框的浮水印／提示文字（0.7.0 之前工具不知道它們存在）：MahApps 的 <c>TextBoxHelper.Watermark</c>、
    /// MaterialDesign 的 <c>HintAssist.Hint</c>、WPF-UI 的 <c>ui:TextBox PlaceholderText</c>，
    /// 以及其他函式庫名為 *.Watermark／*.Hint／*.Placeholder 的附加屬性。
    ///
    /// ⚠ 浮水印不是畫在「TextBox 打字的那塊區域」。LayoutOracle --watermark 在真的視窗裡量（字型一律是 TextBox 自己的）：
    /// - MahApps 2.4 的 TextBox：TextBox 外框 − 10，明寫的 Padding 不影響（打字區是 − 14）；
    /// - MaterialDesign 5.3（2、3 都一樣）的 TextBox：外框 − 明寫的左右 Padding（預設 0；打字區是 − 2）；
    /// - WPF-UI 4.3 的 ui:TextBox：外框 − 21.6，Padding 不影響；
    /// - HandyControl 3.5 的一般 TextBox 根本不畫 InfoElement.Placeholder（要它自己的樣式或控制項）。
    /// 量過的組合以外（別的控制項、別的佈景、明寫的 BorderThickness、換了樣式或範本）一律量不到 —— 位置照樣列出來。
    /// </summary>
    private TextSite? TryWatermarkSite(XElement el, string file)
    {
        if (IsIgnorableNamespace(el.Name.NamespaceName) || el.Name.LocalName.Contains('.', StringComparison.Ordinal)) return null;

        var attr = el.Attributes().FirstOrDefault(a =>
            !a.IsNamespaceDeclaration && a.Name.LocalName.Contains('.', StringComparison.Ordinal)
            && (a.Name.LocalName.EndsWith(".Watermark", StringComparison.Ordinal)
                || a.Name.LocalName.EndsWith(".Hint", StringComparison.Ordinal)
                || a.Name.LocalName.EndsWith(".Placeholder", StringComparison.Ordinal)));
        var wpfUiBox = el.Name == XName.Get("TextBox", WpfUiNamespace) && el.Attribute("PlaceholderText") is not null;
        if (attr is null && !wpfUiBox) return null;

        var (source, text, key) = ClassifyValue(wpfUiBox ? el.Attribute("PlaceholderText")!.Value : attr!.Value);
        if (text is null) return null;

        var sourceText = source == TextSource.Literal ? text
            : key is not null && _sourceStrings.TryGetValue(key, out var known) ? known : null;
        var localizable = source != TextSource.DataBound && BudgetAnalyzer.HasLetter(sourceText ?? text);
        var font = FontSpec.Read(_styles, el, _defaultFont, _options.DefaultFontSize, _language);

        var profile = el.Document?.Annotation<ExternalTheme>()?.Profile?.Id ?? "";
        var isWpfTextBox = ChromeTable.IsWpf(el, "TextBox");
        var lib = wpfUiBox ? "WPF-UI"
            : attr!.Name == XName.Get("TextBoxHelper.Watermark", MahAppsNamespace) ? "MahApps"
            : attr.Name == XName.Get("HintAssist.Hint", MaterialDesignNamespace) ? "MaterialDesign"
            : null;

        AvailableWidth Blocked(string why) => AvailableWidth.NotKnown(WidthStatus.Unmeasurable, why);
        AvailableWidth width;
        double? deduction = null;
        string? why = null;
        if (lib is null)
            why = $"where {(attr is null ? "this placeholder" : attr.Name.LocalName)} is drawn has not been measured";
        else if (!wpfUiBox && !isWpfTextBox)
            why = $"where the {lib} watermark of <{el.Name.LocalName}> is drawn has not been measured (only TextBox)";
        else if (lib == "MahApps" && !profile.StartsWith("MahApps.Metro", StringComparison.Ordinal)
                 || lib == "MaterialDesign" && !profile.StartsWith("MaterialDesignThemes", StringComparison.Ordinal)
                 || lib == "WPF-UI" && !profile.StartsWith("WPF-UI", StringComparison.Ordinal))
            why = $"the {lib} watermark needs the {lib} theme this tool has measured, and this file does not use it";
        else if (el.Attribute("Style") is not null || el.Attribute("Template") is not null
                 || el.Elements().Any(e => e.Name.LocalName.EndsWith(".Style", StringComparison.Ordinal) || e.Name.LocalName.EndsWith(".Template", StringComparison.Ordinal))
                 || _styles.ImplicitStyleMaySetTemplate(el, el.Name.LocalName))
            why = "the box has a style or template other than the theme's default";
        else if (_styles.ResolveEx(el, "BorderThickness", inheritable: false).Kind != ResolveKind.NotSet)
            why = "BorderThickness is set, and the watermark was measured only with the theme's border";
        else if (lib == "MaterialDesign")
        {
            var padding = _styles.ResolveEx(el, "Padding", inheritable: false);
            if (padding.Kind == ResolveKind.NotSet) deduction = 0;
            else if (padding.IsValue && TryHorizontal(padding.Value!, out var lr)) deduction = lr;
            else why = "the box's Padding is not statically readable";
        }
        else deduction = lib == "MahApps" ? 10 : 21.6;

        if (why is not null) width = Blocked(why);
        else
        {
            var outer = _width.OuterWidth(el, 0);
            width = outer.Status != WidthStatus.Known
                ? outer
                : FinalFont(outer with { Px = outer.Px - deduction!.Value, Reason = $"{lib} watermark (LayoutOracle --watermark)" }, font, localizable);
        }

        var ignore = IgnoreReason(el);
        return new TextSite
        {
            File = file,
            Line = WidthResolver.LineOf(el),
            Element = "Watermark",
            Source = source,
            Text = text,
            ResourceKey = key,
            SourceText = sourceText,
            FontFamily = font.Family,
            FontSize = font.Size,
            FontWeight = font.Weight,
            FontStyle = font.Style,
            Language = font.Language,
            DisplayScales = font.Display ? _options.DisplayScales : null,
            Width = width,
            SuppressedReason = ignore is { Length: > 0 } ? ignore : null,
            InvalidIgnore = ignore is { Length: 0 },
        };
    }

    /// <summary>
    /// 一般視窗的 <c>Title</c>：Windows 自己畫在標題列上，放不下時用刪節號縮短。
    /// 標題列的排法（圖示、最小化／最大化／關閉按鈕、系統的標題字型）工具沒有建模，所以量不到，
    /// 但位置要列出來 —— 0.7.0 之前工具不知道它存在（寫死的標題連 hard-coded-text 都不會報）。
    /// 狀態是 <see cref="WidthStatus.DrawnByWindows"/>，不是 Unmeasurable：專案沒有任何辦法讓它量得到，
    /// 算進可解析率的分母只會讓每個專案永久掉幾個百分點（實測 Cornea 100% → 95.2%），那就是永遠開火的閘門。
    /// WindowStyle="None"、WindowChrome（本地或樣式設的）：標題由視窗自己的範本畫（或根本不畫），那裡的文字另外是位置 → 不列。
    /// 只認 WPF 的 Window：MetroWindow 這類子類別的標題畫在它自己的範本裡。
    /// </summary>
    private TextSite? TryTitleSite(XElement el, string file)
    {
        if (el.Parent is not null || !ChromeTable.IsWpf(el, "Window")) return null;
        var (source, text, key) = ExtractText(el, "Title");
        if (text is null) return null;

        var style = _styles.ResolveEx(el, "WindowStyle", inheritable: false);
        if (style.IsValue && IsNone(style.Value)) return null;
        if (el.Attribute(XName.Get("WindowChrome.WindowChrome")) is not null
            || el.Elements().Any(e => e.Name.LocalName == "WindowChrome.WindowChrome")
            || _styles.ResolveEx(el, "WindowChrome.WindowChrome", inheritable: false).Kind != ResolveKind.NotSet)
            return null;

        var sourceText = source == TextSource.Literal ? text
            : key is not null && _sourceStrings.TryGetValue(key, out var known) ? known : null;
        var ignore = IgnoreReason(el);
        var localizable = source != TextSource.DataBound && BudgetAnalyzer.HasLetter(sourceText ?? text);
        var measured = _options.WindowTitleBarWindows11 ? Windows11Title(el, style) : null;
        var width = measured ?? AvailableWidth.NotKnown(WidthStatus.DrawnByWindows,
            "drawn by Windows in the title bar, shortened with an ellipsis; the title bar's layout is not modeled" +
            (_options.WindowTitleBarWindows11 ? "" : " (declare windowTitleBar: \"windows11\" to check titles)"));
        if (measured is { Status: WidthStatus.Known })
            width = FinalFont(width, new FontSpec(TitleFont, TitleSize, 400, FontStyleKind.Normal, null), localizable);

        return new TextSite
        {
            File = file,
            Line = WidthResolver.LineOf(el),
            Element = "Window.Title",
            Source = source,
            Text = text,
            ResourceKey = key,
            SourceText = sourceText,
            FontFamily = measured is null ? _defaultFont : TitleFont,
            FontSize = measured is null ? _options.DefaultFontSize : TitleSize,
            Trim = measured is null ? TrimMode.None : TrimMode.CharacterEllipsis,
            DrawnBySystem = measured is not null,
            Width = width,
            SuppressedReason = ignore is { Length: > 0 } ? ignore : null,
            InvalidIgnore = ignore is { Length: 0 },
        };

        static bool IsNone(string? v) => string.Equals(v?.Trim(), "None", StringComparison.OrdinalIgnoreCase)
                                         || string.Equals(v?.Trim(), "WindowStyle.None", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows 11 畫標題用的字型與大小（實量：跟系統回報的標題字型無關，繁中 Windows 回報 Microsoft JhengHei UI 也一樣）。</summary>
    private const string TitleFont = "Segoe UI";
    private const double TitleSize = 12;

    /// <summary>
    /// Windows 11 的標題列吃掉多少寬度（DIP），鍵是 (WindowStyle, ResizeMode)。
    /// 2026-11-19 在一台 Windows 11 上實量（prototype/TitleBar）：視窗寬 300／400／550／800、顯示縮放 100%／125%／150%／175%，
    /// 一長串 l 的刪節號停在哪裡（比真正的右緣早 1.6～4 DIP，保守），每一組取最大的 —— 全部出自 100%。
    /// 標題文字的寬度：22 句（拉丁、西里爾、希臘、帶重音的字）畫出來的字跟 Segoe UI 12 的線性寬度差在 1 DIP 以內；
    /// GDI 的 hinting 寬度反而寬 7～9 DIP（Windows 11 的標題不是用 GDI 畫的）。
    /// 沒量過的組合（ThreeDBorderWindow 的其他 ResizeMode…）不猜。200% 以上沒量過。
    /// </summary>
    /// 每一組記四種縮放各自的損失（100%、125%、150%、175%），檢查用最大的；報告把四個都寫出來 ——
    /// 回報 3：ZeroCel 的「分割檢視」在 MinWidth 240 下差 2 px，使用者在 125% 看是完整的（125% 只損失 192），
    /// 報告只寫 194 的話使用者不知道該拿哪個縮放去驗。
    /// </summary>
    private static readonly Dictionary<(string Style, string Resize), double[]> Windows11TitleBar = new()
    {
        [("SingleBorderWindow", "CanResize")] = [194.0, 192.0, 192.0, 190.9],
        [("SingleBorderWindow", "CanMinimize")] = [194.0, 192.0, 192.0, 190.9],
        [("SingleBorderWindow", "CanResizeWithGrip")] = [194.0, 192.0, 192.0, 190.9],
        [("SingleBorderWindow", "NoResize")] = [96.0, 93.6, 94.7, 93.1],
        [("ThreeDBorderWindow", "CanResize")] = [200.0, 196.8, 194.7, 194.9],
        [("ToolWindow", "CanResize")] = [76.0, 72.8, 72.7, 72.0],
    };

    private static readonly string[] TitleBarScales = ["100%", "125%", "150%", "175%"];

    /// <summary>宣告了 windowTitleBar: "windows11" 時，一般視窗的標題看得見多寬。這個組合沒量過 → null（照舊 drawn-by-windows）。</summary>
    private AvailableWidth? Windows11Title(XElement window, Resolved style)
    {
        var resize = _styles.ResolveEx(window, "ResizeMode", inheritable: false);
        if (style.IsUnreadable || resize.IsUnreadable)
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, "WindowStyle or ResizeMode of the window is not statically readable");
        var s = style.IsValue ? style.Value!.Trim().Replace("WindowStyle.", "", StringComparison.Ordinal) : "SingleBorderWindow";
        var r = resize.IsValue ? resize.Value!.Trim().Replace("ResizeMode.", "", StringComparison.Ordinal) : "CanResize";
        if (!Windows11TitleBar.TryGetValue((s, r), out var byScale)) return null;
        var lost = byScale.Max();

        // SizeToContent 讓 Width 失效（坑 6）；可以縮的視窗在 assumeWindowMinWidth 下用 MinWidth
        var sizeToContent = _styles.ResolveEx(window, "SizeToContent", inheritable: false);
        if (sizeToContent.IsUnreadable)
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, "SizeToContent of the window is not statically readable");
        if (sizeToContent.IsValue && sizeToContent.Value!.Trim() is "Width" or "WidthAndHeight")
            return AvailableWidth.NotKnown(WidthStatus.NoDeclaredLimit, "the window sizes to its content, so its title bar does too");

        static double? Number(Resolved v) =>
            v.IsValue && double.TryParse(v.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
        var widthValue = _styles.ResolveEx(window, "Width", inheritable: false);
        if (widthValue.IsUnreadable)
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, "Width of the window is not statically readable");
        if (Number(widthValue) is not { } w)
            return AvailableWidth.NotKnown(WidthStatus.NoDeclaredLimit, "the window declares no Width");
        var source = $"Width={w:G}";
        if (_options.AssumeWindowMinWidth && r is "CanResize" or "CanResizeWithGrip"
            && Number(_styles.ResolveEx(window, "MinWidth", inheritable: false)) is { } min && min < w)
        {
            w = min;
            source = $"MinWidth={min:G} (assumeWindowMinWidth)";
        }
        // 每個縮放各剩多少：使用者可以拿報告寫的那個縮放自己驗（回報 3）
        var perScale = string.Join(", ", byScale.Select((l, i) =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Max(0, w - l):0.#} at {TitleBarScales[i]}")));
        return new AvailableWidth(WidthStatus.Known, Math.Max(0, w - lost),
            string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{source} minus the Windows 11 title bar ({s}, {r}); the title has {perScale}, and the narrowest is used"),
            WidthResolver.LineOf(window), true, "window title (windowTitleBar: windows11)");
    }

    /// <summary>Thickness 的左右合計（"5"、"5,2"、"1,2,3,4"）。</summary>
    private static bool TryHorizontal(string thickness, out double sum)
    {
        sum = 0;
        var parts = thickness.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        var nums = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out nums[i])) return false;
        switch (nums.Length)
        {
            case 1: sum = nums[0] * 2; return true;
            case 2: sum = nums[0] * 2; return true;
            case 4: sum = nums[0] + nums[2]; return true;
            default: return false;
        }
    }

    /// <summary>
    /// 版面寬度算得出來還不夠 —— 字型也要讀得出來、度量檔裡要有，這個位置才算「量得到」。
    /// 第一版把這兩種情形照樣算成量到了，然後在判定時默默跳過。
    /// </summary>
    private AvailableWidth FinalWidth(XElement el, FontSpec font, bool localizable)
    {
        var width = _width.Resolve(el);
        if (width.Status != WidthStatus.Known)
        {
            // ⚠ 只知道上界的位置（坑 166、211）check 會拿上界去量字：字型讀不出來、度量檔沒有的話，
            //   那個上界就不能用 —— 以前這條路不經過 FinalFont，綁定的 FontSize 照預設字級量。
            if (width.UpperBoundPx is not null
                && FinalFont(width with { Status = WidthStatus.Known }, font, localizable) is { Status: not WidthStatus.Known } unfit)
                return unfit;
            return width;
        }

        if (el.Name.LocalName == "Run" && el.Parent is { } parent)
        {
            width = RunOnItsLine(el, parent, width);
            if (width.Status != WidthStatus.Known) return width;
        }

        return FinalFont(width, font, localizable);
    }

    /// <summary>寬度已經算得出來的位置：字型也要讀得出來、度量檔裡要有。</summary>
    private AvailableWidth FinalFont(AvailableWidth width, FontSpec font, bool localizable)
    {
        if (font.Unreadable is { } why)
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, why);

        if (_fonts is not null)
        {
            var lookup = _fonts.Resolve(font.Family, font.Weight, font.Style, _defaultFont, font.Language);
            if (lookup.Chain.Count == 0)
            {
                // 圖示字型上的符號不是翻譯對象 —— 不要為了它叫使用者去匯出 Segoe MDL2 Assets
                if (localizable && lookup.MissingFamily is { } family) _missingFonts.Add(family);
                return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, lookup.MissDescription ?? "no font metrics");
            }
        }

        return width;
    }

    /// <summary>
    /// 一個 Run 在它那一行裡看得見多寬。
    ///
    /// ⚠ 第一版只要 Run 有任何兄弟（連 <c>&lt;LineBreak/&gt;</c> 也算）就整個放棄：QuillNest 的條列說明
    ///   （一個 TextBlock 裡好幾個 Run，用 LineBreak 分行）32 處全部量不到。
    ///
    /// - 一個人佔一行（前後是 LineBreak 或段落頭尾）：就是一行普通的文字。
    /// - 跟別的內容同一行、**不換行**：一行從左邊畫起、右邊被裁，所以它看得見的是整行寬**扣掉它前面的內容**
    ///   （跟水平 StackPanel 同一個規則；前面的 Run 是譯文時，check 會用每個語言自己的譯文重算）。
    ///   前面有寬度算不出來的東西（綁定、Span、InlineUIContainer）就量不到。
    /// - 跟別的內容同一行、**會換行**、沒有高度上限：水平方向裁不到任何字，照整行寬度量。
    ///   有高度上限時要整段一起排才知道幾行 —— 不猜。
    /// - 包在 Hyperlink／Span／Underline 裡、而且是裡面唯一的內容：把那層包裝當成這個 Run 本身
    ///   （這三種不改字寬；實查 Playnite 的「Having issues?」連結就是這樣寫的）。
    ///   Bold／Italic 會改字重與樣式，字型讀取沒有套用它們 → 不解。其他情形（包裝裡還有別的內容）也不解。
    /// </summary>
    private AvailableWidth RunOnItsLine(XElement run, XElement parent, AvailableWidth width)
    {
        while (parent.Name.LocalName is "Hyperlink" or "Span" or "Underline" && OnlyContent(parent) == run
               && parent.Parent is { } outer)
        {
            run = parent;
            parent = outer;
        }

        // 這一行：父元素裡、前後兩個 LineBreak 之間的行內內容。
        // 元素之間的空白在 XAML 裡會變成一個空格（LineBreak 兩側的空白會被修掉）。
        // ⚠ 資安稽核 F25：每個 Run 都重切一次整個父元素、把同一行前面的 Run 全部重量一次 —— 一行三千個 Run 是三千的三次方。
        //   切好的行與量過的前綴寬度記在父元素上（InlineLines），每個 Run 只量一次
        var lines = parent.Annotation<InlineLines>() ?? new InlineLines(parent);
        var (lineIndex, segment, index) = lines.LineOf(run);

        var hostIsTextBlock = parent.Name.LocalName.EndsWith("TextBlock", StringComparison.Ordinal);
        if (segment.Count <= 1 && hostIsTextBlock) return width;
        if (!hostIsTextBlock)
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, "shares its line with other inline content");

        var wraps = ParseWrap(_styles.Resolve(parent, "TextWrapping", inheritable: false)) != WrapMode.NoWrap && !width.WrapDefeated;
        if (wraps)
            return HeightOf(parent) is null
                ? width
                : AvailableWidth.NotKnown(WidthStatus.Unmeasurable,
                    "shares a wrapping paragraph with other inline content, and the paragraph's height is limited");

        if (_measurer is null || _fonts is null)
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, "shares its line with other inline content");

        var hostFont = FontSpec.Read(_styles, parent, _defaultFont, _options.DefaultFontSize, _language);
        if (hostFont.Unreadable is { } why) return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, why);
        var hostLookup = _fonts.Resolve(hostFont.Family, hostFont.Weight, hostFont.Style, _defaultFont, hostFont.Language);
        var space = TextMeasure.Measure(" ", hostLookup, hostFont.Size);
        if (hostLookup.Chain.Count == 0 || !space.IsReliable)
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable, "shares its line with other inline content");

        // 前面的內容依序加起來（空格、Run 的寬度）。前綴記住了，加法的順序跟逐個加完全一樣
        if (lines.Before(lineIndex, index, _measurer, space.WidthPx) is not var (before, lookedUp))
            return AvailableWidth.NotKnown(WidthStatus.Unmeasurable,
                "follows inline content on the same line whose width is unknown");
        var used = index < segment.Count && segment[index].SpaceBefore ? before + space.WidthPx : before;

        if (used == 0) return width;
        return width with
        {
            Px = Math.Max(0, width.Px - used),
            TakenByInlineBefore = used,
            DependsOnNeighbourText = width.DependsOnNeighbourText || lookedUp,
        };
    }

    /// <summary>
    /// 一個元素（TextBlock）的行內內容切成行，以及每一行前面幾個 Run 量起來多寬（<see cref="RunOnItsLine"/> 用）。
    /// 掛在元素上；直接子節點一變就重切（<see cref="ShallowCache"/>）。
    /// 量過的寬度只在同一個量測器（同一次 Rescan：同一個語言的字串）、同一個空格寬度下重用。
    /// 文件在一次 Rescan 的位置迴圈裡不會被持久地改動（TryToolTipSite 掛上去的探針馬上拿掉），所以 Run 自己的寬度不會變。
    /// </summary>
    private sealed class InlineLines(XElement owner) : ShallowCache(owner)
    {
        private readonly List<List<(XNode Node, bool SpaceBefore)>> _lines = [];
        private readonly Dictionary<XNode, (int Line, int Index)> _where = new(ReferenceEqualityComparer.Instance);
        private ElementMeasurer? _measuredWith;
        private double _spaceWidth;
        private readonly Dictionary<int, Prefix> _prefixes = [];

        /// <summary>
        /// Used[j]：前 j 個項目（含各自前面的空格）加起來多寬；LookedUp[j]：量它們的時候有沒有查到在地化字串。
        /// Bad：第一個量不出寬度的項目（不是 Run、或 Run 量不出來），-1 = 還沒遇到。
        /// </summary>
        private sealed class Prefix
        {
            public readonly List<double> Used = [0];
            public readonly List<bool> LookedUp = [false];
            public int Bad = -1;
        }

        /// <summary>
        /// 這個節點所在的那一行，以及它在行裡的位置。跟舊的切法一樣：LineBreak 分行，註解、處理指令與屬性元素跳過，
        /// 純空白是一個空格（行首不算）。找不到這個節點時（不會發生）是最後一行、位置在行尾。
        /// </summary>
        public (int LineIndex, List<(XNode Node, bool SpaceBefore)> Line, int Index) LineOf(XNode node)
        {
            Refresh();
            return _where.TryGetValue(node, out var at)
                ? (at.Line, _lines[at.Line], at.Index)
                : (_lines.Count - 1, _lines[^1], _lines[^1].Count);
        }

        /// <summary>
        /// 一行裡前 <paramref name="count"/> 個項目加起來多寬（不含第 count 個自己前面的空格）。
        /// 中間有量不出寬度的項目時回 null。每個 Run 只量一次：後面的位置接著前面量到的地方往下加。
        /// </summary>
        public (double Used, bool LookedUp)? Before(int lineIndex, int count, ElementMeasurer measurer, double spaceWidth)
        {
            if (!ReferenceEquals(measurer, _measuredWith) || spaceWidth != _spaceWidth)
            {
                _prefixes.Clear();
                _measuredWith = measurer;
                _spaceWidth = spaceWidth;
            }

            var line = _lines[lineIndex];
            if (!_prefixes.TryGetValue(lineIndex, out var prefix)) _prefixes[lineIndex] = prefix = new Prefix();

            while (prefix.Bad < 0 && prefix.Used.Count <= count)
            {
                var j = prefix.Used.Count - 1;
                var (node, spaceBefore) = line[j];
                var used = prefix.Used[j];
                if (spaceBefore) used += spaceWidth;
                var lookupsBefore = measurer.ResourceLookups;
                if (node is XElement e && e.Name.LocalName == "Run" && measurer.DesiredWidth(e, 0) is { } w)
                {
                    used += w;
                    prefix.Used.Add(used);
                    prefix.LookedUp.Add(prefix.LookedUp[j] || measurer.ResourceLookups > lookupsBefore);
                }
                else
                    prefix.Bad = j;
            }

            if (prefix.Bad >= 0 && prefix.Bad < count) return null;
            return (prefix.Used[count], prefix.LookedUp[count]);
        }

        private void Refresh()
        {
            if (!ChildrenStale) return;
            _lines.Clear();
            _where.Clear();
            _prefixes.Clear();

            var segment = new List<(XNode Node, bool SpaceBefore)>();
            var pendingSpace = false;
            for (var node = Owner.FirstNode; node is not null; node = node.NextNode)
            {
                if (node is XComment or XProcessingInstruction) continue;
                if (node is XText t && string.IsNullOrWhiteSpace(t.Value)) { pendingSpace = true; continue; }
                if (node is XElement e && e.Name.LocalName.Contains('.', StringComparison.Ordinal)) continue;   // 屬性元素
                if (node is XElement br && br.Name.LocalName == "LineBreak")
                {
                    _lines.Add(segment);
                    segment = [];
                    pendingSpace = false;
                    continue;
                }
                _where[node] = (_lines.Count, segment.Count);
                segment.Add((node, pendingSpace && segment.Count > 0));
                pendingSpace = false;
            }
            _lines.Add(segment);
            ChildrenStale = false;
        }
    }

    /// <summary>元素裡唯一的內容（不算空白、註解與屬性元素）；有零個或好幾個時回 null。</summary>
    private static XNode? OnlyContent(XElement e)
    {
        XNode? only = null;
        foreach (var node in e.Nodes())
        {
            if (node is XComment or XProcessingInstruction) continue;
            if (node is XText t && string.IsNullOrWhiteSpace(t.Value)) continue;
            if (node is XElement p && p.Name.LocalName.Contains('.', StringComparison.Ordinal)) continue;
            if (only is not null) return null;
            only = node;
        }
        return only;
    }

    /// <summary>宣告的高度上界（垂直裁切判定要用）：Height 與 MaxHeight 取小的。讀不出來當成沒有。</summary>
    private double? HeightOf(XElement el)
    {
        double? result = null;
        foreach (var property in (ReadOnlySpan<string>)["Height", "MaxHeight"])
        {
            var r = _styles.ResolveEx(el, property, inheritable: false);
            if (r.IsValue && WidthResolver.TryLength(r.Value, out var h) && (result is null || h < result))
                result = h;
        }
        return result;
    }

    private static bool IsIgnorableNamespace(string ns) =>
        ns.Contains("ignore", StringComparison.OrdinalIgnoreCase) ||
        ns.Contains("/blend/", StringComparison.OrdinalIgnoreCase) ||
        ns == "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>屬性值是字面文字、資源字串還是綁定。</summary>
    private (TextSource, string?, string?) ClassifyValue(string raw)
    {
        var v = raw.Trim();
        if (v.Length == 0) return (TextSource.Literal, null, null);

        // "{}" 是 XAML 的跳脫前綴：{}{0} 其實是字面的 "{0}"
        if (v.StartsWith("{}", StringComparison.Ordinal))
            return (TextSource.Literal, v[2..], null);

        if (v.StartsWith('{'))
        {
            var key = ResourceKeyOf(v) ?? StringResourceKeyOf(v);
            return key is not null
                ? (TextSource.Resource, v, key)
                : (TextSource.DataBound, v, null);
        }

        // 屬性值裡的換行在 XML 剖析時已經被正規化成空格；&#x0a; 寫的才是真的換行，保留
        return (TextSource.Literal, v, null);
    }

    private (TextSource, string?, string?) ExtractText(XElement el, string property)
    {
        var local = el.Name.LocalName;

        if (el.Attribute(property)?.Value is { } raw)
            return ClassifyValue(raw);

        // 屬性元素寫法：<Button.Content>Save</Button.Content>
        var holder = el.Elements().FirstOrDefault(e => e.Name.LocalName == $"{local}.{property}");
        if (holder is not null)
            return !holder.HasElements && !string.IsNullOrWhiteSpace(holder.Value)
                ? (TextSource.Literal, TextRules.ElementText(holder), null)
                : (TextSource.Literal, null, null);

        // 直接寫在元素內容裡：<TextBlock>Save</TextBlock>、<Button>Save</Button>。
        // 只有內容屬性就是文字屬性的元素才算（<GroupBox>…</GroupBox> 的內容不是標題）。
        if (property is "Text" or "Content" && !el.HasElements && !string.IsNullOrWhiteSpace(el.Value))
            return (TextSource.Literal, TextRules.ElementText(el), null);

        return (TextSource.Literal, null, null);
    }

    /// <summary>
    /// <c>{DynamicResource K}</c>／<c>{StaticResource K}</c>，而且 K 是某個字串字典裡的字串。
    /// 不是字串的資源（圖示、幾何圖形）不是文字。
    /// </summary>
    private string? StringResourceKeyOf(string markup) =>
        StyleIndex.ResourceKeyOf(markup) is { } key && _stringKeys.Contains(key) ? key : null;

    /// <summary>從標記延伸抽出資源鍵。認得的寫法：
    /// <c>{x:Static p:Resources.Save}</c>、<c>{Binding Source={x:Static p:Resources.Save}}</c>、
    /// 以及常見的本地化標記延伸 <c>{loc:Translate Save}</c>／<c>{lex:Loc Save}</c>。
    ///
    /// ⚠ **整個值就是它**才算。第一版用不設錨點的比對，於是
    ///   <c>{Binding Name, Converter={x:Static local:Converters.Upper}}</c> 被當成資源鍵 <c>Upper</c>。</summary>
    internal static string? ResourceKeyOf(string markup)
    {
        var m = StaticResourceStringRegex().Match(markup);
        if (!m.Success) m = BindingToStaticRegex().Match(markup);
        if (m.Success)
        {
            // path 長這樣：p:Strings.Save、local:Resources.Dialog_Title、Strings.Save
            // 鍵是最後一段。⚠ 第一版的 regex 用 [\w.]*? 去吃前綴，而 \w 不含冒號 ——
            //   於是 {x:Static p:Strings.Save} 整個比對失敗，所有資源字串被誤判成「綁資料」
            //   然後被濾掉。示範專案第一次跑就是 0 個位置。
            var path = m.Groups["path"].Value;
            var dot = path.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < path.Length) return path[(dot + 1)..];
            return null;
        }

        // ⚠ 要在 LocExtensionRegex 之前：它的鍵只收 [\w.]，帶專案範圍的 x:Uid 鍵會被截成範圍的第一段
        m = UidKeyRegex().Match(markup);
        if (m.Success) return m.Groups["key"].Value;

        m = LocExtensionRegex().Match(markup);
        return m.Success ? m.Groups["key"].Value : null;
    }

    // {x:Static p:Resources.Save} → Save ；{x:Static local:Strings.Dialog_Title} → Dialog_Title
    [GeneratedRegex(@"^\{\s*x:Static\s+(?:Member\s*=\s*)?(?<path>[\w.:]+)\s*\}$")]
    private static partial Regex StaticResourceStringRegex();

    // {Binding Source={x:Static p:Resources.Save}}（可以帶 Mode=OneWay）
    [GeneratedRegex(@"^\{\s*Binding\s+Source\s*=\s*\{\s*x:Static\s+(?<path>[\w.:]+)\s*\}\s*(?:,\s*Mode\s*=\s*\w+\s*)?\}$")]
    private static partial Regex BindingToStaticRegex();

    // {loc:Translate Save} / {lex:Loc Save} / {i18n:Translate Key=Save}
    [GeneratedRegex(@"^\{\s*(?:loc|lex|i18n|tr|l10n|lang)\s*:\s*\w+\s+(?:Key\s*=\s*)?(?<key>[\w.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LocExtensionRegex();

    private static WrapMode ParseWrap(string? v) => v?.Trim().ToLowerInvariant() switch
    {
        "wrap" => WrapMode.Wrap,
        "wrapwithoverflow" => WrapMode.WrapWithOverflow,
        _ => WrapMode.NoWrap,
    };

    private static TrimMode ParseTrim(string? v) => v?.Trim().ToLowerInvariant() switch
    {
        "characterellipsis" => TrimMode.CharacterEllipsis,
        "wordellipsis" => TrimMode.WordEllipsis,
        _ => TrimMode.None,
    };

    /// <summary>
    /// &lt;!-- xamlfit-ignore: 理由 --&gt; 管它後面的下一個元素。理由必填。
    ///
    /// ⚠ 中間可以隔別的註解：XamlContrast、XamlKeys、XamlA11y 各有自己的 ignore，會疊在同一個元素上。
    ///   0.12.0 只看最近的那一個註解，所以後面又跟著 xamlcontrast-ignore 的就失效了。隔了元素才停。
    ///   被註解掉的元素（註解內容以 &lt; 開頭）與文字（CDATA 也是）也算隔了內容：前面的 ignore 管的是它，把草稿註解掉不能讓 ignore 改壓下一個。
    ///   四支工具同一條規則（註解與 PI 跳過，內容就停）；那個 ignore 當成無效的來警告，不沉默。
    ///   最靠近的 xamlfit-ignore 說了算，無效也不往更遠的找。
    /// </summary>
    /// <returns>理由；有寫 ignore 但沒有理由、或隔了被註解掉的元素或文字是空字串（無效，呼叫端會警告）；沒寫是 null。</returns>
    internal static string? IgnoreReason(XElement el)
    {
        // ⚠ 資安稽核 F13：XNode.PreviousNode 每一步都從父節點的第一個子節點走起（LINQ to XML 的子節點是單向串列）。
        //   往回走過 N 個註解是 N 的平方；N 個兄弟元素各問一次也是。前面只有幾個節點時照舊往回走；
        //   多的時候整個容器順著走一次，把每個元素的答案記在容器上（IgnoreMap，容器的子節點一變就作廢）
        XContainer? container = (XContainer?)el.Parent ?? el.Document;
        if (container is null) return null;
        if (container.Annotation<IgnoreMap>() is { } map) return map.ReasonOf(el);

        var position = 0;
        for (var node = container.FirstNode; node is not null && node != el; node = node.NextNode)
            if (++position > XmlLookup.Small) return new IgnoreMap(container).ReasonOf(el);

        var before = new List<XNode>();
        for (var node = el.PreviousNode; node is not null and not XElement; node = node.PreviousNode) before.Add(node);
        return IgnoreReasonFrom(before);
    }

    /// <param name="before">元素前面、到上一個元素為止的節點，**由近到遠**。</param>
    private static string? IgnoreReasonFrom(IReadOnlyList<XNode> before)
    {
        var stranded = false;
        foreach (var node in before)
        {
            if (node is XText text) stranded |= !string.IsNullOrWhiteSpace(text.Value);
            if (node is not XComment c) continue;
            if (ParseIgnore(c.Value) is { } reason) return stranded ? "" : reason;
            stranded |= c.Value.AsSpan().TrimStart().StartsWith("<");
        }
        return null;
    }

    /// <summary>一個容器裡每個子元素的 <see cref="IgnoreReason"/>，順著子節點走一次算完。</summary>
    private sealed class IgnoreMap(XContainer container) : ShallowCache(container)
    {
        private readonly Dictionary<XElement, string> _reasons = new(ReferenceEqualityComparer.Instance);

        public string? ReasonOf(XElement el)
        {
            if (ChildrenStale)
            {
                _reasons.Clear();
                var pending = new List<XNode>();
                for (var node = Owner.FirstNode; node is not null; node = node.NextNode)
                {
                    if (node is not XElement e)
                    {
                        pending.Add(node);
                        continue;
                    }
                    pending.Reverse();   // 由近到遠，跟往回走的順序一樣
                    if (IgnoreReasonFrom(pending) is { } reason) _reasons[e] = reason;
                    pending.Clear();
                }
                ChildrenStale = false;
            }
            return _reasons.TryGetValue(el, out var found) ? found : null;
        }
    }

    /// <summary>
    /// 註解要以 xaml…-ignore **開頭**才算（「TODO 拿掉下面的 xamlfit-ignore」不是）。
    /// 一個註解可以寫好幾支工具的，每一支的理由到下一支為止；第二支起要有冒號才算數
    /// （「xamlcontrast-ignore: 理由同 xamlfit-ignore」只是提到它）。
    /// </summary>
    internal static string? ParseIgnore(string comment)
    {
        var t = comment.Trim();
        var first = IgnoreStartRegex().Match(t);
        if (!first.Success) return null;

        var marks = new List<Match> { first };
        marks.AddRange(NextIgnoreRegex().Matches(t, first.Length));
        for (var i = 0; i < marks.Count; i++)
        {
            if (marks[i].Groups["tool"].Value != "xamlfit") continue;
            var end = i + 1 < marks.Count ? marks[i + 1].Index : t.Length;
            var reason = t[(marks[i].Index + marks[i].Length)..end].Trim();
            return i + 1 < marks.Count ? reason.TrimEnd(';', ',', ' ', '\t', '\r', '\n') : reason;
        }
        return null;
    }

    [GeneratedRegex(@"^(?<tool>xaml[a-z0-9]*)-ignore(?![\w-])\s*:?")]
    private static partial Regex IgnoreStartRegex();

    [GeneratedRegex(@"(?<![\w-])(?<tool>xaml[a-z0-9]*)-ignore\s*:")]
    private static partial Regex NextIgnoreRegex();
}
