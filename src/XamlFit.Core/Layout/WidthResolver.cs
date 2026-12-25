using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using XamlFit.Core.Xaml;

namespace XamlFit.Core.Layout;

/// <summary>掛在 XDocument 上：這個檔案受哪個外部佈景影響（MaterialDesign、wpfui…）。</summary>
/// <param name="Profile">量過的佈景（版本相符、範圍裡沒有別的沒量過的佈景）；null = 不知道它把控制項改成怎樣。</param>
public sealed record ExternalTheme(string Name, ThemeProfile? Profile = null);

/// <summary>同一排（水平 StackPanel、DockPanel）的兄弟怎麼算進一個元素的寬度。</summary>
public enum RowSharing
{
    /// <summary>
    /// 扣掉整排其他所有兄弟：這個元素長到多寬，**整排**都還留在畫面裡。給譯者的預算用這個 ——
    /// 一個按鈕的譯文把後面的按鈕擠出去，問題出在它身上。
    /// </summary>
    WholeRow,

    /// <summary>
    /// 只扣排在它**前面**的兄弟：WPF 實際的排法（依文件順序，前面的拿到它要的寬度，後面的被擠掉）。
    /// 檢查模式用這個 —— 要報的是**哪一個真的被裁**。
    ///
    /// ⚠ CorpusRender 實測 Playnite 的崩潰視窗：用 WholeRow 檢查時工具把整排都報出來（111 筆誤報），
    ///   而真正被擠掉的最後一個按鈕在空間變成 0 時被當成「算不出來」而漏報（43 筆）。
    /// </summary>
    Preceding,
}

/// <summary>
/// 從文字元素往上走到根，算出它實際**看得見**的像素寬。
///
/// 最重要的一條原則：
///
/// > **寧可說「量不到」，也不要算出一個偏大的數字。**
/// > 可用寬度高估 = 把「裝不下」說成「裝得下」，那是這支工具最嚴重的失敗。
///
/// 所以凡是「有人設定了、但靜態讀不出來」的東西（綁定的 Width、專案外的樣式、被換掉的範本、
/// 第三方控制項的內距），一律是 <see cref="WidthStatus.Unmeasurable"/>，不是「當成沒設定」。
///
/// ── 演算法 ──
///
/// 一路走到根，沿途每一個寬度上界都是一個**候選**，答案是所有候選裡最小的那個。
/// 第一版在遇到第一個上界就停，WPF 實測那是錯的：
/// <c>MaxWidth="300"</c> 的 TextBlock 放在 100 寬的欄裡只看得到 100；連明寫 <c>Width="300"</c> 也一樣。
///
/// 路上遇到算不下去的東西（擋路者）時不立刻放棄 —— 它上面如果根本沒有上界，
/// 答案仍然是「查不到上界」而不是「量不到」。規則是：
///
/// - 擋路者**之前**記下的候選仍然有效（它們不經過擋路者）
/// - 擋路者之後又遇到上界：外層可能更窄但算不出來。
///   這時如果手上有一個**明寫的 <c>Width</c>** 候選，就採用它（作者明確決定了那個框的大小；
///   框本身被外層裁掉屬於版面問題，列在已知限制）；只有 <c>MaxWidth</c> 候選則不行 ——
///   MaxWidth 只是天花板，真正的寬度來自外層。
///
/// 規則的實查來源見 CLAUDE.md 的坑表與 docs/M6-全面重讀.md。
/// </summary>
public sealed class WidthResolver
{
    private readonly ChromeTable _chrome;
    private readonly StyleIndex _styles;
    private readonly IElementMeasurer? _measurer;

    /// <param name="measurer">給得出元素期望寬度時，Grid 的 <c>Auto</c>／<c>*</c> 欄與兄弟分寬度的面板就解得開。
    /// 傳 null 就退回量不到。</param>
    public RowSharing Sharing { get; init; } = RowSharing.WholeRow;

    /// <summary>
    /// 走到一份檔案的根元素（UserControl、Page）時，它被放在哪些地方：放它的那些元素（在別的檔案裡）與那些檔案的相對路徑。
    /// null 或空 = 沒有任何 XAML 放它 → 「查不到上界」。由掃描器提供（照 x:Class 對 <c>&lt;views:Name/&gt;</c>）。
    ///
    /// ⚠ 回報 2 §3-2（ZeroCel）：351 處「一路到根都沒有寬度上限」—— 它們全在 UserControl 裡，走到根就停了，
    ///   而放它的主視窗明明寫了 Width="1280"。順著放置關係接著往上走，數字就有了（不是宣告，是讀出來的）。
    /// </summary>
    public Func<XElement, IReadOnlyList<(XElement Element, string File)>?>? PlacementsOf
    {
        get => _placementsOf;
        set { _placementsOf = value; _configGeneration = -1; }   // 走訪的備忘取決於它：換了就整個丟掉（見「快取」一節）
    }

    private Func<XElement, IReadOnlyList<(XElement Element, string File)>?>? _placementsOf;

    /// <summary>
    /// 視窗可以縮小時，用它的 MinWidth（而不是 Width）當上界：回答「視窗縮到最小時裝不裝得下」。
    /// 使用者在設定檔開（assumeWindowMinWidth），預設關；報告會說寬度來自 MinWidth。沒有 MinWidth 的視窗照舊用 Width。
    /// </summary>
    public bool AssumeWindowMinWidth { get; init; }

    /// <summary>
    /// 快顯（ContextMenu、ToolTip、Popup、子選單）最寬可以到多寬（DIP），使用者在設定檔宣告（popupMaxWidth）。
    /// 快顯跟著內容變寬、不裁切，所以預設不檢查（回「查不到上界」）；宣告之後，快顯裡的文字就拿它當上界，
    /// 扣掉快顯宿主量到的內距（LayoutOracle --popups）。報告標明上界來自宣告。選單列（Menu）的項目不算：它會換列。
    /// </summary>
    public double? PopupMaxWidth { get; init; }

    /// <summary>
    /// Visibility 轉換器的鍵 → 綁定的值是 true 還是 false 時看得見（設定檔的 visibilityConverters）。
    /// 同一排裡兩個元素綁同一個屬性、轉換器相反時，兩個不會同時出現（回報 3：ZeroCel 批次匯出的「跟隨各 .zcel 內設定」
    /// 與「輸入框 + 1–60，僅整數」）—— 算其中一個的寬度時不扣另一個。WPF 內建的 BooleanToVisibilityConverter 不用宣告。
    /// </summary>
    public IReadOnlyDictionary<string, bool> VisibilityConverters { get; init; } = new Dictionary<string, bool>();

    public WidthResolver(ChromeTable chrome, StyleIndex? styles = null, IElementMeasurer? measurer = null)
    {
        _chrome = chrome;
        _styles = styles ?? new StyleIndex();
        _measurer = measurer;
        // 範本裡常見的「系統捲軸寬度」寫法要解得開（見 StyleIndex.SystemScrollBarWidth）
        _styles.SystemScrollBarWidth ??= chrome.ScrollBarWidth;
        if (measurer is ElementMeasurer own) own.Attach(this);
    }

    // 範本／樣式宿主：寬度由使用端決定
    private static readonly HashSet<string> TemplateHosts = new(StringComparer.Ordinal)
    {
        "ControlTemplate", "DataTemplate", "ItemsPanelTemplate", "HierarchicalDataTemplate",
        "Style", "Setter", "ResourceDictionary",
    };

    /// <summary>項目寬度來自另一套尺寸系統的容器 —— 不解。DataGrid：儲存格寬度來自 DataGridColumn。</summary>
    private static readonly string[] SeparatelySized = ["DataGrid"];

    /// <summary>範本裡有 ScrollViewer、而且**預設水平捲軸是 Auto** 的清單控制項。</summary>
    private static readonly string[] ScrollingLists = ["ListBox", "ListView", "TreeView"];

    /// <summary>會把項目排進面板的控制項（換了 ItemsPanel 就不知道怎麼排）。</summary>
    private static readonly string[] ItemsHosts = ["ItemsControl", "ListBox", "ListView", "ComboBox", "TreeView", "StatusBar"];

    /// <summary>本身就是容器的項目：清單不會再包一層，ItemTemplate 也不套在它們身上。</summary>
    private static readonly string[] ItemContainers = ["ComboBoxItem", "ListBoxItem", "ListViewItem", "TreeViewItem", "StatusBarItem"];

    /// <summary>子元素放在這些屬性裡是一般的內容位置。其他屬性元素（Icon、Footer、Tag…）不知道會被排在哪。</summary>
    private static readonly HashSet<string> ContentProperties = new(StringComparer.Ordinal)
    {
        "Content", "Child", "Children", "Items", "Inlines", "Blocks",
    };

    public AvailableWidth Resolve(XElement site) => Resolve(site, 0);

    /// <param name="depth">解巢狀 Grid 時會再呼叫自己（Grid 裡的 Grid），這是遞迴深度上限。</param>
    internal AvailableWidth Resolve(XElement site, int depth)
    {
        if (depth > 6)
            return Blocked(WidthStatus.Unmeasurable, "layout nesting is too deep to resolve");

        // 同一個容器（Grid、UniformGrid、放 UserControl 的元素）每個位置都會再解一次 —— 備忘（見「快取」一節）
        return Cacheable(site)
            ? Memo(_walks, (site, depth, false, _templateDepth), () => ResolveCore(site, depth), ForReplay)
            : ResolveCore(site, depth);
    }

    private AvailableWidth ResolveCore(XElement site, int depth)
    {
        var siteName = site.Name.LocalName;

        // 分頁標籤排在一列、各自依內容決定寬度，放不下會換到下一列 —— 不會被裁
        if (EndsWithAny(siteName, "TabItem"))
            return Blocked(WidthStatus.NoDeclaredLimit, "tab headers size to their content");

        // 欄標題：寬度來自欄自己，跟清單多寬無關
        if (ColumnHeaderKey(siteName) is { } headerKey)
            return ResolveColumnHeader(site, headerKey, depth);

        var walk = new Walk(this);
        return walk.Run(site, depth);
    }

    /// <summary>
    /// 元素自己的外框能有多寬（不扣它自己的內距；它自己能不能捲動也不算 —— 那影響的是它的內容）。
    /// 給 DataGrid 的星號欄用：欄寬從 DataGrid 本身的寬度分出來。
    /// </summary>
    internal AvailableWidth OuterWidth(XElement element, int depth)
    {
        if (depth > 6) return Blocked(WidthStatus.Unmeasurable, "layout nesting is too deep to resolve");

        // ⚠ 資安稽核 F18：放 UserControl 的地方一層層往外展開（每層 k 個放置點、六層就是 k^6 次走訪），沒有備忘時
        //   幾 KB 的 XAML 就能讓掃描跑上幾小時。同一個放置元素在同一個深度的答案只算一次。
        return Cacheable(element)
            ? Memo(_walks, (element, depth, true, _templateDepth), () => new Walk(this) { OuterOnly = true }.Run(element, depth), ForReplay)
            : new Walk(this) { OuterOnly = true }.Run(element, depth);
    }

    // ───────────────────────── 快取 ─────────────────────────
    //
    // ⚠ 資安稽核 F8／F12／F18／F24／F27／F30／F43（2026-12-25）：同一排、同一個 Grid、同一串放置關係裡的每個位置
    //   都把兄弟、整個 Grid、整串放置關係從頭再算一次，幾 KB 到 1 MB 的 XAML 就能讓 CI 跑到逾時。
    //   這裡的快取全部是**精確的備忘**（同樣的輸入 → 同樣的答案），不是上限；結果一個位元都不能變（語料比對逐位元組相同）。
    //
    // 為什麼精確：
    // - 範圍：一個 WidthResolver 只活一次 Rescan（XamlScanner 每次 Rescan 都 new 一個新的）。會改變答案的設定 ——
    //   RowSharing、assumeWindowMinWidth、popupMaxWidth、visibilityConverters、量測器的字型／字串表／語言 ——
    //   都是建構時定的，所以快取天生不會在兩次不同輸入的掃描之間共用。
    // - 鍵：元素本身（參考相等）加上會改變答案的參數 —— 遞迴深度（各處的 depth 上限）、OuterOnly、
    //   範本巢狀深度 _templateDepth（TemplateChrome 的三層上限：TabControl 的標籤是在範本計算裡量的）。
    // - 文件樹在一次 Rescan 的解析期間不變（StyleIndex 的 ScopeOf、TypedTemplateHost 的註記也都依賴這一點）。
    //   例外只有兩個：XamlScanner.TryToolTipSite 暫時掛上又拿掉的探針（掛著的時候不解寬度，拿掉後樹跟原本一樣），
    //   與 TemplateChrome 的複本（框寬在兩次解析之間會改）—— 複本裡的元素一律不進快取（<see cref="TemplateClone"/>）。
    // - 計數：量兄弟時查在地化字串的次數決定 DependsOnNeighbourText 與報告的 NeighbourTextUses。
    //   命中時把「重算一遍會查幾次」補回去（<see cref="Memo"/>）。重算一遍跟第一次算不一定一樣多：
    //   第一次算時 TemplateChrome 沒命中、量了範本裡的東西，重算時它命中了就不會再量 —— 那一段記在 _settled，不補。
    // - 只寫一次的快取（_templateChrome、TypedHost、StyleIndex 的）讓「之後重算」跟「第一次算」走同一條路：
    //   重算碰到的鍵都是第一次算時已經存在、值不會再變的鍵。所以備忘的值就是重算會得到的值。

    /// <summary>TemplateChrome 的複本文件掛這個：裡面的元素不進任何快取（框寬在兩次解析之間會改）。</summary>
    private sealed class TemplateClone;

    private readonly record struct Memoized<T>(T Value, int Lookups, int Misses);

    private readonly Dictionary<(XElement Element, int Depth, bool OuterOnly, int TemplateDepth), Memoized<AvailableWidth>> _walks = [];
    private readonly Dictionary<(XElement Element, int Depth, int TemplateDepth), Memoized<double?>> _desired = [];

    /// <summary>TemplateChrome 第一次算（沒命中、存進 _templateChrome）時查的次數：之後重算會命中，不會再查。</summary>
    private (int Lookups, int Misses) _settled;

    /// <summary>範本預算擋掉的次數（<see cref="TemplateBudget"/>）。期間算出來的東西是那個情境下的，不進快取。</summary>
    private int _refusals;

    private static bool Cacheable(XElement e) => e.Document?.Annotation<TemplateClone>() is null;

    private (int Lookups, int Misses) Tally() =>
        _measurer is ElementMeasurer m ? (m.ResourceLookups, m.ResourceMisses) : (0, 0);

    /// <summary>
    /// 備忘：命中時把「重算一遍會查幾次在地化字串」補回量測器的計數。
    /// <paramref name="forReplay"/>：存進去的值裡如果有取決於計數的部分，照重算的計數修正（見 <see cref="ForReplay"/>）。
    /// </summary>
    private T Memo<TKey, T>(Dictionary<TKey, Memoized<T>> cache, TKey key, Func<T> compute, Func<T, int, T>? forReplay = null)
        where TKey : notnull
    {
        EnsureFresh();
        if (cache.TryGetValue(key, out var hit))
        {
            (_measurer as ElementMeasurer)?.Replay(hit.Lookups, hit.Misses);
            return hit.Value;
        }

        var before = Tally();
        var settled = _settled;
        var refusals = _refusals;
        var value = compute();
        if (_refusals != refusals) return value;

        var after = Tally();
        var lookups = after.Lookups - before.Lookups - (_settled.Lookups - settled.Lookups);
        var misses = after.Misses - before.Misses - (_settled.Misses - settled.Misses);
        cache[key] = new Memoized<T>(forReplay is null ? value : forReplay(value, lookups), lookups, misses);
        return value;
    }

    /// <summary>
    /// 量測器的字串表、宣告寬度、語言或 PlacementsOf 換過：取決於它們的備忘全部丟掉。
    /// XamlScanner 每次 Rescan 都換新的解析器，這只保護「同一個解析器換設定重量」的用法（測試裡有）。
    /// 只讀 XML 的快取（Visibility、資源鍵、動畫、依型別範本的候選、欄定義）跟這些設定無關，留著。
    /// </summary>
    private void EnsureFresh()
    {
        var generation = (_measurer as ElementMeasurer)?.Generation ?? 0;
        if (generation == _configGeneration) return;
        _walks.Clear();
        _desired.Clear();
        _autoWidths.Clear();
        _gridSolutions.Clear();
        _starSplits.Clear();
        _sideTemplates.Clear();
        _rows.Clear();
        _configGeneration = generation;
    }

    private int _configGeneration = -1;

    /// <summary>
    /// DependsOnNeighbourText 是「這次走訪期間有沒有查到在地化字串」。第一次走訪時查到、但查的全在後來會命中的
    /// TemplateChrome 裡，重算就不會查 —— 存進備忘的是重算會得到的那個值。
    /// </summary>
    private static AvailableWidth ForReplay(AvailableWidth value, int lookups) =>
        value.DependsOnNeighbourText && lookups == 0 ? value with { DependsOnNeighbourText = false } : value;

    /// <summary>兄弟、Auto 欄子元素的期望寬度（備忘；沒有量測器時 null）。</summary>
    internal double? MeasureDesired(XElement element, int depth)
    {
        if (_measurer is not { } measurer) return null;
        return Cacheable(element)
            ? Memo(_desired, (element, depth, _templateDepth), () => measurer.DesiredWidth(element, depth))
            : measurer.DesiredWidth(element, depth);
    }

    /// <summary>
    /// 一排（水平 StackPanel、StatusBar、DockPanel）的子元素，與每個子元素查一次就好的東西（資安稽核 F12）。
    /// 子元素、Visibility 綁定、Dock 與最小寬度只讀 XML 與樣式（文件樹在一次 Rescan 裡不變）；
    /// 期望寬度是 <see cref="_desired"/> 裡同一筆備忘的副本，依量測深度分開放（見 <see cref="RowDesired"/>）。
    /// </summary>
    private sealed class Row
    {
        public Row(WidthResolver owner, XElement panel)
        {
            Children = LayoutChildren(panel);
            Visible = new (string, bool)?[Children.Count];
            Dock = new bool?[Children.Count];
            MinimumWidth = new double?[Children.Count];
            for (var i = 0; i < Children.Count; i++)
            {
                Index.TryAdd(Children[i], i);
                Visible[i] = owner.VisibleWhen(Children[i]);
                Dock[i] = Walk.Dock(Children[i]);
            }
        }

        public List<XElement> Children { get; }
        public Dictionary<XElement, int> Index { get; } = [];
        public (string Source, bool WhenTrue)?[] Visible { get; }
        public bool?[] Dock { get; }
        public double?[] MinimumWidth { get; }
        public Dictionary<(int Depth, int TemplateDepth), Memoized<double?>?[]> Desired { get; } = [];
    }

    private readonly Dictionary<XElement, Row> _rows = [];

    /// <summary>這一排的表；複本裡的面板沒有（照原本的方式逐一查）。</summary>
    private Row? RowOf(XElement panel)
    {
        if (!Cacheable(panel)) return null;
        EnsureFresh();
        if (!_rows.TryGetValue(panel, out var row)) _rows[panel] = row = new Row(this, panel);
        return row;
    }

    /// <summary>
    /// 第 i 個子元素的期望寬度 = <see cref="MeasureDesired"/>，只是命中時不用查字典：
    /// 第一次照常經過 MeasureDesired（沒命中就算、存進 _desired），之後直接用存下來的那一筆、照樣補計數。
    /// MeasureDesired 沒存（範本預算擋過、量測器不是 ElementMeasurer）就不記，下次再問它一次 —— 跟原本一樣。
    /// </summary>
    private double? RowDesired(Row row, int i, int depth)
    {
        if (_measurer is null) return null;
        var key = (depth, _templateDepth);
        if (!row.Desired.TryGetValue(key, out var slots)) row.Desired[key] = slots = new Memoized<double?>?[row.Children.Count];
        if (slots[i] is { } hit)
        {
            (_measurer as ElementMeasurer)?.Replay(hit.Lookups, hit.Misses);
            return hit.Value;
        }
        var value = MeasureDesired(row.Children[i], depth);
        if (_desired.TryGetValue((row.Children[i], depth, _templateDepth), out var stored)) slots[i] = stored;
        return value;
    }

    /// <summary>給 <see cref="GridSolver"/> 用：經過備忘的量測器。</summary>
    private sealed class CachedMeasurer(WidthResolver owner) : IElementMeasurer
    {
        public double? DesiredWidth(XElement element, int depth) => owner.MeasureDesired(element, depth);
    }

    private readonly Dictionary<XElement, List<ColumnSpec>> _gridColumns = [];
    private readonly Dictionary<(XElement Grid, int Column, int Depth, int TemplateDepth), Memoized<(double? Width, string Reason)>> _autoWidths = [];
    private readonly Dictionary<(XElement Grid, double Available, int Depth, int TemplateDepth), Memoized<GridSolver.Distribution>> _gridSolutions = [];

    /// <summary>Grid 的欄定義（只讀屬性與資源，不量任何東西）。</summary>
    internal List<ColumnSpec> GridColumns(XElement grid, Func<List<ColumnSpec>> read)
    {
        if (!Cacheable(grid)) return read();
        if (!_gridColumns.TryGetValue(grid, out var specs)) _gridColumns[grid] = specs = read();
        return specs;
    }

    /// <summary>Auto 欄的寬度：每個 Grid、每一欄算一次，不是每個位置各算一次（資安稽核 F24）。</summary>
    internal (double? Width, string Reason) GridAutoWidth(XElement grid, int column, int depth, Func<(double? Width, string Reason)> compute) =>
        Cacheable(grid) ? Memo(_autoWidths, (grid, column, depth, _templateDepth), compute) : compute();

    /// <summary>不含 Auto 探針的整組欄寬（固定、Auto、星號分配）：跟問的是哪個子元素無關（資安稽核 F24／F26）。</summary>
    internal GridSolver.Distribution GridDistribution(XElement grid, double available, int depth, Func<GridSolver.Distribution> compute) =>
        Cacheable(grid) ? Memo(_gridSolutions, (grid, available, depth, _templateDepth), compute) : compute();

    /// <summary>一次往上走的狀態。拆成類別是因為區域函式抓太多變數之後很難讀。</summary>
    private sealed class Walk(WidthResolver owner)
    {
        // ⚠ 記帳規則（WPF 的版面語意）：
        //   一個元素的 Width 是**外框**寬 —— 它自己的 Padding 與 BorderThickness 在 Width 裡面，
        //   但它的 Margin 在 Width 外面。
        //   所以：上界在元素 E 身上時，只扣 E 的內距／chrome，不扣 E 的 Margin；
        //        經過元素 E 往上走時，E 的 Margin 與內距／chrome 都要扣。
        private double _deductions;

        /// <summary>
        /// _deductions 裡確定落在文字右邊的部分（右邊的 Margin、Padding、BorderThickness…）。
        /// 水平 StackPanel 用無限寬量子元素：太長的子元素保持原寬、被外層裁掉，右邊這段在裁切線外，
        /// 不會擋到文字（LayoutOracle「trailing:」實測；DockPanel、Grid、Border 會把內容縮窄，右邊這段照算）。
        /// 只在檢查模式（Preceding）原諒；預算要讓整個控制項留在畫面裡。
        /// </summary>
        private double _trailing;
        private bool _trailingAllowed = true;

        /// <summary>量的是起點元素自己的外框（見 <see cref="OuterWidth"/>）。</summary>
        public bool OuterOnly { get; init; }
        private bool _usedChrome;
        private bool _assumedScrollBar;
        private bool _wrapDefeated;

        /// <summary>
        /// 文字換行用的寬度是不是已經定了。WPF 量文字用的是 Measure 傳下來的約束：
        /// 往上走遇到第一個**確定的**上界（明寫的 Width、固定欄、解出來的欄）時，再上面的東西只會裁切、不會改變換行；
        /// 遇到用無限寬量子元素的容器時，它底下的 Width／MaxWidth 候選就是換行寬度，一個都沒有才是「換行失效」。
        /// </summary>
        private bool _wrapSettled;
        private double? _wrapPx;

        /// <summary>扣過同一排兄弟的寬度。這時「沒有剩下空間」是真的結果（WPF 把它擠到看不見），
        /// 不是「內距比上界還大、我們一定算錯了」。</summary>
        private bool _rowShared;

        /// <summary>同一排有寬度量不到的兄弟：只扣了它的最小寬度，算出來的是上界（見 <see cref="AvailableWidth.UpperBoundPx"/>）。</summary>
        private string? _upperOnly;

        private (double Px, string Source, XElement At, double Deducted)? _best;
        private bool _anchored;                              // 手上有明寫 Width 的候選
        private (WidthStatus Status, string Reason)? _pending;   // 第一個擋路者
        private bool _boundAfterPending;                     // 擋路者之後還有上界

        private void Block(WidthStatus status, string reason) => _pending ??= (status, reason);

        private void Candidate(double boundPx, string source, XElement at, double deducted, bool definitive)
        {
            if (_pending is not null) { _boundAfterPending = true; return; }
            var px = boundPx - deducted;
            if (_best is null || px < _best.Value.Px) _best = (px, source, at, deducted);
            if (definitive)
            {
                _anchored = true;
                // 第一個確定的上界就是 Measure 傳給文字的約束（它底下的 MaxWidth 候選已經夾在 _best 裡）
                if (!_wrapSettled) { _wrapSettled = true; _wrapPx = _best.Value.Px; }
            }
        }

        /// <summary>
        /// 走到用無限寬量子元素的容器（水平 StackPanel、StatusBar、WrapPanel、Grid 的 Auto 欄）。
        ///
        /// ⚠ 回報 1（ZeroCel CanvasView.xaml:1171）：<c>&lt;TextBlock Width="120" TextWrapping="Wrap"/&gt;</c> 放在水平
        ///   StackPanel 裡，第一版一律報「換行失效」並判成溢出 72 px。WPF 實測（Measure(∞,∞)）它折成兩行、寬 120：
        ///   FrameworkElement.MeasureCore 先把可用寬度夾到元素自己的 Width／MaxWidth，父層給無限寬也一樣。
        ///   「換行失效」只在元素與這個容器之間**一層都沒有寬度上界**時成立。
        /// </summary>
        private void Unconstrained()
        {
            if (_wrapSettled) return;
            _wrapSettled = true;
            if (_best is { } b) _wrapPx = b.Px;
            else _wrapDefeated = true;
        }

        /// <summary>上面不會再有上界了（走到根、快顯、可水平捲動）。</summary>
        private AvailableWidth Open(string reason)
        {
            // ⚠ 坑 211：手上有明寫的 Width（_anchored），上面又有擋路者、擋路者之後還有上界時，那個上界可能比這個
            //   Width 窄 —— 太寬的元素保持原寬、被外層裁掉（坑 72）。以前一律回 Known(b)：WinUiOracle 水平 StackPanel 裡
            //   Width=360 的 TextBlock、前面有兄弟與樣式設的 Spacing，WinUI 畫出 343、工具說 360（錯在「放得下」那一邊）。
            //   現在回「量不到、最多 b」（坑 166 的形狀）：check 連上界都放不下照報，放得下不判。
            //   擋路者之後**沒有**上界（一路到根都沒有）時照舊是 Known(b)：沒有東西裁它。
            if (_best is { } anchored && _anchored && _boundAfterPending && _pending is { } blocker)
            {
                var known = Known(anchored);
                return known.IsMeasurable
                    ? known with { Status = blocker.Status, Reason = blocker.Reason, UpperBoundPx = Math.Max(0, known.Px) }
                    : known;
            }
            if (_best is { } b && (!_boundAfterPending || _anchored)) return Known(b);
            if (_boundAfterPending && _pending is { } p) return Blocked(p.Status, p.Reason);
            return Blocked(WidthStatus.NoDeclaredLimit, reason);
        }

        /// <summary>遇到最後一個硬上界（固定欄、解出來的欄、UniformGrid 的格子）—— 再往上不是加減關係，在這裡結算。</summary>
        private AvailableWidth Closed(double boundPx, string source, XElement at)
        {
            Candidate(boundPx, source, at, _deductions, definitive: true);
            return Open("");
        }

        /// <summary>上面有上界，但那個上界算不出來。</summary>
        private AvailableWidth Unknown(WidthStatus status, string reason)
        {
            Block(status, reason);
            _boundAfterPending = true;
            return Open("");
        }

        /// <summary>走進範本或資源字典：寬度由使用端決定。</summary>
        private AvailableWidth TemplateExit(string where)
        {
            if (_best is { } b && _anchored) return Known(b);
            return Blocked(WidthStatus.InTemplate, where);
        }

        private int _resourceLookupsAtStart;

        private AvailableWidth Known((double Px, string Source, XElement At, double Deducted) b)
        {
            if (_upperOnly is { } upperWhy)
                return Blocked(WidthStatus.Unmeasurable, upperWhy) with
                {
                    UpperBoundPx = Math.Max(0, b.Px),
                    DependsOnNeighbourText = owner.ResourceLookups > _resourceLookupsAtStart,
                };

            if (b.Px <= 0 && !_rowShared)
                return Blocked(WidthStatus.Unmeasurable,
                    $"insets ({b.Deducted:F1}) exceed the bound ({b.Source})");

            if (b.Px <= 0)
                return new AvailableWidth(WidthStatus.Known, 0, b.Source, LineOf(b.At), _usedChrome,
                    // budget 扣的是整排（讓後面的也留在畫面裡），check 只扣前面的（回報 3：第一顆前面什麼都沒有，說「前面的」讓人看不懂）
                    owner.Sharing == RowSharing.Preceding
                        ? "the controls before it in the same row already take all the width"
                        : "the other controls in the same row already take all the width (budget keeps the whole row on screen)")
                {
                    WrapDefeated = true,
                    DependsOnNeighbourText = owner.ResourceLookups > _resourceLookupsAtStart,
                };

            return new AvailableWidth(
                WidthStatus.Known, b.Px, b.Source, LineOf(b.At), _usedChrome,
                $"minus {b.Deducted:F1} DIP of insets{(_usedChrome ? " and control chrome" : "")}" +
                (_assumedScrollBar
                    ? $", assuming a visible vertical scroll bar ({owner._chrome.ScrollBarWidth:F1} DIP)"
                    : ""))
            {
                AssumedScrollBar = _assumedScrollBar,
                WrapDefeated = _wrapDefeated,
                // 換行寬度比看得見的寬：外層把它裁掉了（Width="300" 放在 100 寬的欄裡、或在水平 StackPanel 裡被兄弟擠出去）
                WrapPx = _wrapSettled && !_wrapDefeated && _wrapPx is { } wrap && wrap > b.Px + 0.01 ? wrap : null,
                DependsOnNeighbourText = owner.ResourceLookups > _resourceLookupsAtStart,
            };
        }

        public AvailableWidth Run(XElement site, int depth)
        {
            _resourceLookupsAtStart = owner.ResourceLookups;

            // 由右到左的版面：「右邊」在文字前面，不能原諒
            var flow = owner._styles.ResolveEx(site, "FlowDirection", inheritable: true);
            if (flow.IsUnreadable || (flow.IsValue && !IsOneOf(flow.Value, "LeftToRight"))) _trailingAllowed = false;
            var theme = ThemeOf(site);
            XElement? headerOwner = null;   // 下一個元素是「標題內容」的擁有者 → 用標題區的內距
            var siteHasHeaderText = site.Attribute("Header") is not null
                                    && EndsWithAny(site.Name.LocalName, "GroupBox", "Expander", "HeaderedContentControl");

            XElement? cur = site;

            while (cur is not null)
            {
                var local = cur.Name.LocalName;
                var isSite = ReferenceEquals(cur, site);

                if (TemplateHosts.Contains(local))
                {
                    // 依型別、沒有 key 的 DataTemplate（MVVM 換頁）：同一個資源範圍裡只有一個地方畫得出它時，從那裡接著走
                    if (local == "DataTemplate" && owner.TypedTemplateHost(cur) is { Host: { } host })
                    {
                        cur = host;
                        continue;
                    }
                    return TemplateExit(local == "DataTemplate" && owner.TypedTemplateHost(cur) is { Why: { } why }
                        ? $"inside <{local}> ({why})" : $"inside <{local}>");
                }

                // 規則：快顯與依內容決定大小的宿主不受外層寬度約束（實查：QuillNest NoteEditorWindow.xaml:838）
                double? popupStop = null;   // 使用者宣告了快顯的最大寬度：這一層扣完內距就用它結算
                if (!isSite && ContentSizedReason(cur) is { } sized)
                {
                    var isHeader = ReferenceEquals(cur, headerOwner);
                    if (owner.PopupMaxWidth is { } popupMax && !isHeader && EndsWithAny(local, "ContextMenu", "ToolTip", "Popup"))
                        popupStop = popupMax;
                    else if (owner.PopupMaxWidth is { } subMax && !isHeader && EndsWithAny(local, "MenuItem") && ChromeTable.IsWpf(cur))
                    {
                        // 從子項目走到它所屬的 MenuItem：子項目畫在這個 MenuItem 打開的子選單（一個 Popup）裡
                        var submenu = owner._chrome.Lookup(XName.Get("MenuItem.Submenu", cur.Name.NamespaceName), ThemeOf(cur));
                        if (submenu.Kind != ChromeKind.Control)
                            return Unknown(WidthStatus.Unmeasurable, "the chrome of a submenu popup is unknown");
                        _usedChrome = true;
                        Candidate(subMax, $"popupMaxWidth={subMax:G} (declared) on the submenu of <{local}>", cur, _deductions + submenu.Chrome, definitive: true);
                        return Open($"submenu of <{local}> (popupMaxWidth)");
                    }
                    else if (!isHeader || owner.PopupMaxWidth is null)
                        // 沒宣告 popupMaxWidth 的快顯：原因只寫「依內容決定大小」的話，使用者沒有線索
                        // 知道這一格**查得了**，只是要他宣告一個上界。ToolTip 那條路早就這樣講了
                        // （XamlScanner 的 implicit tooltip），選單與 Popup 沒有 —— 這裡補齊。
                        // ⚠ 判定一個位元都沒動（照舊 NoDeclaredLimit、照舊不擋版），改的只有那句話。
                        return Open(owner.PopupMaxWidth is null && IsPopupHost(local)
                            ? sized + "; declare popupMaxWidth to check it"
                            : sized);
                }

                // 分頁的內容畫在 TabControl 的內容區，不在 TabItem 裡面 ——
                // TabItem 自己的 Width／Padding／Margin 描述的是標籤，跟內容無關（LayoutOracle 實測）
                if (!isSite && EndsWithAny(local, "TabItem")) { cur = LayoutParent(cur, ref headerOwner, depth, out var exit0); if (exit0 is not null) return exit0; continue; }

                // LayoutTransform 會改變版面尺寸（放大 1.5 倍的文字需要 1.5 倍的空間）
                if (cur.Attribute("LayoutTransform") is not null
                    || cur.Elements().Any(e => e.Name.LocalName.EndsWith(".LayoutTransform", StringComparison.Ordinal)))
                    Block(WidthStatus.Unmeasurable, $"<{local}> has a LayoutTransform");

                // 水平可捲動 → 文字不會被裁（量外框時，起點自己的捲動影響的是它的內容，不是它自己）
                if (!(isSite && OuterOnly))
                    switch (owner.HorizontalScroll(cur))
                    {
                        case (true, var why): return Open(why);
                        case (null, var why): Block(WidthStatus.Unmeasurable, why); break;
                    }

                // 這個元素內部吃掉的寬度
                // MenuItem 的「內容」就是它的 Header（ChromeGen 量的 85 就是放 Header 量的），不走標題區的表
                var useHeader = (ReferenceEquals(cur, headerOwner) || (isSite && siteHasHeaderText)) && !EndsWithAny(local, "MenuItem");
                var inner = isSite && OuterOnly ? new InsetResult(0, false, false, null)
                    : useHeader ? owner.HeaderInset(cur, theme) : owner.InnerInset(cur, theme);
                if (inner.Blocked is { } innerWhy) Block(WidthStatus.Unmeasurable, innerWhy);
                else { _usedChrome |= inner.UsedChrome; _assumedScrollBar |= inner.AssumedScrollBar; }

                // 這個元素身上的寬度上界
                var bound = owner.WidthBound(cur);
                switch (bound.Kind)
                {
                    case BoundKind.Unreadable:
                        return Unknown(WidthStatus.Unmeasurable, bound.Why);
                    case BoundKind.SizesToContent:
                        return Open(bound.Why);
                    case BoundKind.Value:
                        Candidate(bound.Px, $"{bound.Which}={bound.Px:G} on <{local}>", cur,
                            _deductions + inner.Inset, bound.Definitive);
                        break;
                }

                if (popupStop is { } popupWidth)
                {
                    Candidate(popupWidth, $"popupMaxWidth={popupWidth:G} (declared) on <{local}>", cur, _deductions + inner.Inset, definitive: true);
                    return Open($"popup content (<{local}>, popupMaxWidth)");
                }

                // 往上走：這個元素的 Margin 與內距都吃掉寬度
                var margin = owner.Thickness(cur, "Margin");
                if (margin.Blocked is { } marginWhy) Block(WidthStatus.Unmeasurable, marginWhy);
                _deductions += inner.Inset + margin.Sum;
                if (inner.Blocked is null && margin.Blocked is null) _trailing += Math.Min(inner.Trailing, inner.Inset) + margin.Right;
                else _trailingAllowed = false;

                var parent = LayoutParent(cur, ref headerOwner, depth, out var exit);
                if (exit is not null) return exit;
                if (parent is null) break;

                var step = Step(parent, cur, depth);
                if (step is not null) return step;

                cur = parent;
            }

            // 走到這份檔案的根：它可能被放在別的檔案裡（UserControl 放在視窗的某一欄），從放它的元素接著往上走
            if (cur is { Parent: null } root && owner.PlacementsOf?.Invoke(root) is { Count: > 0 } placements)
                return ViaPlacements(root, placements, depth);

            return Open("no width bound found up to the root");
        }

        /// <summary>
        /// 從每一個放這份檔案的元素往上解它的外框寬，取最窄的當這裡的上界（_deductions 已經含從文字到根的每一層）。
        /// 任何一個放它的地方算不出來 → 量不到（那個地方可能更窄）；全部都查不到上界 → 查不到上界；
        /// 有的查不到上界、有的算得出來 → 用算得出來的最窄值（查不到上界的那個地方不會裁得更窄）。
        /// 根元素的 Margin 已經在迴圈裡扣了；放它的元素自己寫的 Margin 由它那段解析扣。
        /// </summary>
        private AvailableWidth ViaPlacements(XElement root, IReadOnlyList<(XElement Element, string File)> placements, int depth)
        {
            if (depth > 6) return Blocked(WidthStatus.Unmeasurable, "layout nesting is too deep to resolve");
            var rootName = root.Name.LocalName;

            double? narrowest = null;
            var narrowestSource = "";
            var narrowestAt = root;
            string? open = null;

            foreach (var (el, file) in placements)
            {
                var w = owner.OuterWidth(el, depth + 1);
                var where = $"placed in {file}:{LineOf(el)}";
                switch (w.Status)
                {
                    case WidthStatus.Known:
                        if (narrowest is null || w.Px < narrowest)
                        {
                            narrowest = w.Px;
                            narrowestSource = $"{w.BoundSource}, where <{rootName}> is {where}";
                            narrowestAt = el;
                        }
                        _usedChrome |= w.UsedChromeTable;
                        _assumedScrollBar |= w.AssumedScrollBar;
                        break;
                    case WidthStatus.NoDeclaredLimit:
                        open ??= $"<{rootName}> is {where}, and from there {w.Reason}";
                        break;
                    default:
                        return Unknown(w.Status, $"<{rootName}> is {where}, and from there: {w.Reason}");
                }
            }

            if (narrowest is { } px) return Closed(px, narrowestSource, narrowestAt);
            return Open(open ?? "no width bound found up to the root");
        }

        /// <summary>
        /// 最近的版面父層，穿過屬性元素（&lt;Grid.Children&gt;、&lt;Button.Content&gt;）。
        /// ⚠ 屬性元素不是版面層級，但**放在哪個屬性裡**決定了語意：
        ///   <c>.ToolTip</c> 是快顯、<c>.Resources</c> 是資源、<c>.Header</c> 用的是標題區的內距。
        /// </summary>
        private XElement? LayoutParent(XElement cur, ref XElement? headerOwner, int depth, out AvailableWidth? exit)
        {
            exit = null;
            var parent = cur.Parent;

            while (parent is not null && parent.Name.LocalName.Contains('.', StringComparison.Ordinal))
            {
                var full = parent.Name.LocalName;
                var prop = full[(full.LastIndexOf('.') + 1)..];
                var holder = parent.Parent;

                switch (prop)
                {
                    case "Resources":
                        exit = TemplateExit($"inside <{full}>");
                        return null;

                    case "ToolTip" when owner.PopupMaxWidth is { } tipMax && !EndsWithAny(cur.Name.LocalName, "ToolTip"):
                        {
                            // <Button.ToolTip><TextBlock/></Button.ToolTip>：WPF 把內容包進一個 ToolTip 控制項，它的內距照表
                            var tip = owner._chrome.Lookup(XName.Get("ToolTip", cur.Name.NamespaceName), ThemeOf(cur));
                            if (tip.Kind != ChromeKind.Control) { exit = Unknown(WidthStatus.Unmeasurable, "the chrome of the implicit ToolTip is unknown"); return null; }
                            _usedChrome = true;
                            Candidate(tipMax, $"popupMaxWidth={tipMax:G} (declared) on the implicit <ToolTip>", cur, _deductions + tip.Chrome, definitive: true);
                            exit = Open("popup content (ToolTip, popupMaxWidth)");
                            return null;
                        }

                    case "ToolTip" or "ContextMenu":
                        // 屬性元素寫法（<Button.ToolTip>、<Button.ContextMenu>）走到這裡。
                        // 跟上面 ContentSizedReason 那條同一件事：沒宣告上界的時候要說得出逃生口。
                        exit = Open(owner.PopupMaxWidth is null
                            ? $"popup content (<{full}>); declare popupMaxWidth to check it"
                            : $"popup content (<{full}>)");
                        return null;

                    case "Header" when holder is not null:
                        {
                            var holderName = holder.Name.LocalName;
                            if (EndsWithAny(holderName, "TabItem"))
                            {
                                exit = Open("tab headers size to their content");
                                return null;
                            }
                            if (ColumnHeaderKey(holderName) is { } key)
                            {
                                var column = owner.ResolveColumnHeader(holder, key, depth);
                                exit = column.Status switch
                                {
                                    WidthStatus.Known => Closed(column.Px, column.BoundSource, holder),
                                    WidthStatus.NoDeclaredLimit => Open(column.Reason),
                                    _ => Unknown(column.Status, column.Reason),
                                };
                                if (column.Status == WidthStatus.Known) _usedChrome = true;
                                return null;
                            }
                            headerOwner = holder;
                            break;
                        }

                    default:
                        if (!ContentProperties.Contains(prop))
                            Block(WidthStatus.Unmeasurable,
                                $"placed through <{full}>, a property this tool does not model");
                        break;
                }

                parent = holder;
            }

            return parent;
        }

        /// <summary>從 child 跨到 parent 這一步：parent 怎麼把寬度分給 child。回傳非 null 表示在這裡結算。</summary>
        private AvailableWidth? Step(XElement parent, XElement child, int depth)
        {
            var pLocal = parent.Name.LocalName;

            if (EndsWithAny(pLocal, SeparatelySized))
            {
                Block(WidthStatus.NeedsItems,
                    $"inside <{pLocal}>, whose cell widths come from its columns");
                return null;
            }

            if (EndsWithAny(pLocal, ItemsHosts) && HasCustomItemsPanel(parent))
            {
                Block(WidthStatus.NeedsItems, $"<{pLocal}> has a custom ItemsPanel");
                return null;
            }

            // ⚠ 項目不是容器（ComboBoxItem…）而清單有 ItemTemplate：WPF 把項目包進容器，**透過範本畫出來**，
            //   畫在畫面上的是範本裡的文字（字級、字重都是範本的），不是項目元素自己。
            //   CorpusRender 實測 ScreenToGif 編輯器的字重下拉選單：範本 FontSize="14"，工具照項目的 12 去量，21 筆誤報。
            if (EndsWithAny(pLocal, ItemsHosts) && child.Parent == parent && !child.Name.LocalName.Contains('.', StringComparison.Ordinal)
                && !EndsWithAny(child.Name.LocalName, ItemContainers)
                && (HasProperty(parent, "ItemTemplate") || HasProperty(parent, "ItemTemplateSelector")
                    || owner._styles.ResolveEx(parent, "ItemTemplate", inheritable: false).Kind != ResolveKind.NotSet
                    || owner._styles.ResolveEx(parent, "ItemTemplateSelector", inheritable: false).Kind != ResolveKind.NotSet))
            {
                Block(WidthStatus.InTemplate, $"<{pLocal}> draws its items through its ItemTemplate");
                return null;
            }

            if (EndsWithAny(pLocal, ScrollingLists))
            {
                if (pLocal.EndsWith("ListView", StringComparison.Ordinal) && HasProperty(parent, "View"))
                {
                    Block(WidthStatus.NeedsItems, $"<{pLocal}> lays its items out in GridView columns");
                    return null;
                }

                var list = owner.ListItemBinding(parent);
                if (list.Open is { } openWhy) return Open(openWhy);
                if (list.Blocked is { } listWhy) Block(WidthStatus.Unmeasurable, listWhy);
                _deductions += list.ScrollBar;
                _assumedScrollBar |= list.ScrollBar > 0;
                return null;
            }

            if (!ChromeTable.IsWpf(parent)) return null;   // 第三方面板：InnerInset 已經把它標成擋路者

            switch (pLocal)
            {
                case "StackPanel" or "VirtualizingStackPanel":
                    {
                        var o = owner._styles.ResolveEx(parent, "Orientation", inheritable: false);
                        if (o.IsUnreadable)
                            Block(WidthStatus.Unmeasurable, $"Orientation of <{pLocal}> is not statically readable");
                        else if (o.IsValue && IsOneOf(o.Value, "Horizontal"))
                        {
                            if (owner.StyledSpacing(parent, "Spacing") is { } spacingWhy) Block(WidthStatus.Unmeasurable, spacingWhy);
                            // WPF 實測：水平 StackPanel 用無限寬量子元素 —— 沒有自己的寬度時 Wrap 不會換行，
                            // 排在前面的兄弟把它往右推，整排超出面板的部分被裁掉。
                            // 預算 = 面板寬 − 其他**所有**兄弟（讓後面的兄弟也留在畫面裡）。
                            Unconstrained();
                            Share(parent, child, $"a horizontal <{pLocal}>", _ => true, depth);
                            if (owner.Sharing == RowSharing.Preceding && _trailingAllowed && _trailing > 0)
                                _deductions -= _trailing;
                            _trailing = 0;
                        }
                        return null;
                    }

                case "StatusBar":
                    // 預設的 ItemsPanel 是 DockPanel：項目往左靠、各自依內容決定寬度
                    Unconstrained();
                    Share(parent, child, "a <StatusBar>", _ => true, depth);
                    return null;

                case "DockPanel":
                    DockShare(parent, child, depth);
                    return null;

                case "BulletDecorator":
                    {
                        // 項目符號（核取方塊的方框、選項按鈕的圓點）排在左邊，內容拿剩下的寬度
                        foreach (var bullet in parent.Elements()
                                     .Where(e => e.Name.LocalName == "BulletDecorator.Bullet")
                                     .SelectMany(e => e.Elements()))
                        {
                            if (owner.MeasureDesired(bullet, depth + 1) is { } w) { _deductions += w; continue; }
                            Block(WidthStatus.Unmeasurable,
                                $"shares the width of a <BulletDecorator> with its bullet <{bullet.Name.LocalName}>, whose width is not statically knowable");
                            break;
                        }
                        return null;
                    }

                case "WrapPanel":
                    {
                        // 子元素用 ItemWidth（沒設就是無限寬）去量，超出面板寬的部分被裁掉。
                        // 有 ItemWidth 時它就是換行寬度（先記候選再標無限寬，不然會被當成換行失效）
                        var item = owner._styles.ResolveEx(parent, "ItemWidth", inheritable: false);
                        if (item.IsUnreadable)
                            Block(WidthStatus.Unmeasurable, "ItemWidth of <WrapPanel> is not statically readable");
                        else if (item.IsValue && TryLength(item.Value, out var itemWidth))
                            Candidate(itemWidth, $"ItemWidth={itemWidth:G} on <WrapPanel>", parent, _deductions, definitive: true);
                        Unconstrained();
                        return null;
                    }

                case "UniformGrid":
                    {
                        if (owner.UniformColumns(parent) is not { } columns)
                        {
                            Block(WidthStatus.Unmeasurable, "the column count of <UniformGrid> is not statically knowable");
                            return null;
                        }
                        if (_pending is not null) return null;

                        var own = owner.Resolve(parent, depth + 1);
                        return own.Status switch
                        {
                            WidthStatus.Known => ClosedVia(own, own.Px / columns, $"UniformGrid cell (1/{columns} of {own.Px:F1})", parent),
                            WidthStatus.NoDeclaredLimit => Open(own.Reason),
                            WidthStatus.InTemplate => TemplateExit(own.Reason),
                            _ => Unknown(own.Status, own.Reason),
                        };
                    }
            }

            if (!IsGrid(pLocal)) return null;

            if (pLocal == "Grid" && owner.StyledSpacing(parent, "ColumnSpacing") is { } columnSpacingWhy
                && parent.Element(parent.Name.Namespace + "Grid.ColumnDefinitions")?.Elements().Count() >= 2)
            {
                Block(WidthStatus.Unmeasurable, columnSpacingWhy);
                return null;
            }

            var (state, why, fixedWidth) = owner.GridColumn(parent, child);

            if (state == GridState.Fixed)
                return Closed(fixedWidth, $"fixed Grid column ({why})", parent);

            if (state == GridState.Flexible)
            {
                if (_pending is not null) return null;   // 反正算不出來，交給上面決定是「量不到」還是「沒上界」

                var (solved, ownWidth) = owner.TrySolveGrid(parent, child, depth);
                if (solved.Width is { } solvedWidth && ownWidth is not null)
                {
                    if (solved.Unconstrained) Unconstrained();
                    _rowShared |= solved.Squeezed;
                    return ClosedVia(ownWidth, solvedWidth, $"solved Grid {solved.Reason}", parent);
                }

                // 解不開。Grid 自己如果沒有上界，往上走也不會遇到上界，結果仍然是「查不到上界」
                Block(WidthStatus.NeedsGrid, solved.Reason);
            }

            return null;
        }

        /// <summary>經由另一次解析（容器自己的寬度）結算：把那次解析的旗標併進來。</summary>
        private AvailableWidth ClosedVia(AvailableWidth own, double boundPx, string source, XElement at)
        {
            _usedChrome |= own.UsedChromeTable;
            _assumedScrollBar |= own.AssumedScrollBar;
            if (own.WrapDefeated) Unconstrained();
            return Closed(boundPx, source, at);
        }

        /// <summary>跟兄弟元素共用寬度：把符合條件的兄弟的期望寬度扣掉。算不出來就是擋路者。</summary>
        private void Share(XElement panel, XElement child, string what, Func<XElement, bool> counts, int depth)
        {
            _rowShared = true;
            var passedChild = false;
            var groups = new Conditional(owner, child);

            // ⚠ 資安稽核 F12：一排 N 個子元素、每個位置都要掃一遍兄弟 —— N² 步免不了（扣的順序就是浮點數加的順序，
            //   要逐位元相同就不能先加好一個總和再減）。所以每一步要便宜：兄弟清單、Visibility 綁定、期望寬度、
            //   最小寬度都放在這一排的表裡（見 RowOf），一步只剩陣列存取與一次加法。
            if (owner.RowOf(panel) is { } row)
            {
                var childVisible = owner.VisibleWhen(child);
                for (var i = 0; i < row.Children.Count; i++)
                {
                    var sibling = row.Children[i];
                    if (ReferenceEquals(sibling, child)) { passedChild = true; continue; }
                    if (passedChild && owner.Sharing == RowSharing.Preceding) break;
                    if (!counts(sibling)) continue;
                    var visible = row.Visible[i];
                    if (Exclusive(visible, childVisible)) continue;

                    if (owner.RowDesired(row, i, depth + 1) is { } w)
                    {
                        _deductions += groups.Add(visible, w);
                        continue;
                    }

                    if (UpperOnly(row, i, $"shares the width of {what} with <{sibling.Name.LocalName}>, whose width is not statically knowable", groups)) continue;
                    return;
                }
                _deductions += groups.Widest();
                return;
            }

            foreach (var sibling in LayoutChildren(panel))
            {
                if (ReferenceEquals(sibling, child)) { passedChild = true; continue; }
                if (passedChild && owner.Sharing == RowSharing.Preceding) break;
                if (!counts(sibling)) continue;
                if (owner.MutuallyExclusive(sibling, child)) continue;

                if (owner.MeasureDesired(sibling, depth + 1) is { } w)
                {
                    _deductions += groups.Add(sibling, w);
                    continue;
                }

                if (UpperOnly(sibling, $"shares the width of {what} with <{sibling.Name.LocalName}>, whose width is not statically knowable", groups)) continue;
                return;
            }
            _deductions += groups.Widest();
        }

        /// <summary>跟 <see cref="MutuallyExclusive"/> 同一個判斷，用已經查好的綁定。</summary>
        private static bool Exclusive((string Source, bool WhenTrue)? a, (string Source, bool WhenTrue)? b) =>
            a is { } va && b is { } vb && va.Source == vb.Source && va.WhenTrue != vb.WhenTrue;

        /// <summary>
        /// 同一排裡 Visibility 綁同一個來源的兄弟（見 <see cref="MutuallyExclusive"/>）：「true 時看得見」的一組與「false 時」的一組
        /// 不會同時出現，整排只扣寬的那一組（回報 3 複驗：批次匯出那一排的 CheckBox 仍把兩組都扣了，可用 11.0、扣了 305）。
        /// 跟目標同一個來源的兄弟：條件相反的已經跳過，條件相同的跟目標一起出現 → 照扣。
        /// </summary>
        private sealed class Conditional(WidthResolver owner, XElement child)
        {
            private readonly string? _childSource = owner.VisibleWhen(child)?.Source;
            private readonly Dictionary<string, (double WhenTrue, double WhenFalse)> _groups = new(StringComparer.Ordinal);

            /// <summary>現在要扣多少（有條件的先記著，最後由 <see cref="Widest"/> 一次扣）。</summary>
            public double Add(XElement sibling, double width) => Add(owner.VisibleWhen(sibling), width);

            public double Add((string Source, bool WhenTrue)? visible, double width)
            {
                if (visible is not { } c || c.Source == _childSource) return width;
                var g = _groups.GetValueOrDefault(c.Source);
                _groups[c.Source] = c.WhenTrue ? (g.WhenTrue + width, g.WhenFalse) : (g.WhenTrue, g.WhenFalse + width);
                return 0;
            }

            public double Widest() => _groups.Values.Sum(g => Math.Max(g.WhenTrue, g.WhenFalse));
        }

        /// <summary>
        /// 同一排有寬度量不到的兄弟：扣掉它確定的最小寬度、繼續算，結果只是上界（<see cref="AvailableWidth.UpperBoundPx"/>）。
        /// 沒有量測器的時候退回原本的「卡住」。
        /// </summary>
        private bool UpperOnly(XElement sibling, string why, Conditional groups)
        {
            if (owner._measurer is not ElementMeasurer measurer)
            {
                Block(WidthStatus.Unmeasurable, why);
                return false;
            }
            _deductions += groups.Add(sibling, measurer.MinimumWidth(sibling));
            _upperOnly ??= why;
            return true;
        }

        /// <summary>同上，用一排的表（最小寬度只讀樣式，算一次）。</summary>
        private bool UpperOnly(Row row, int i, string why, Conditional groups)
        {
            if (owner._measurer is not ElementMeasurer measurer)
            {
                Block(WidthStatus.Unmeasurable, why);
                return false;
            }
            _deductions += groups.Add(row.Visible[i], row.MinimumWidth[i] ??= measurer.MinimumWidth(row.Children[i]));
            _upperOnly ??= why;
            return true;
        }

        /// <summary>
        /// DockPanel（LayoutOracle 實測）：每個子元素拿到「前面的兄弟佔剩的」寬度。
        /// 靠左／靠右的兄弟佔掉自己的期望寬度；靠上／靠下的不佔水平空間。
        /// 最後一個子元素預設填滿剩餘空間（LastChildFill），它沒有最低需求。
        /// </summary>
        private void DockShare(XElement panel, XElement child, int depth)
        {
            var fill = owner._styles.ResolveEx(panel, "LastChildFill", inheritable: false);
            if (fill.IsUnreadable)
            {
                Block(WidthStatus.Unmeasurable, "LastChildFill of <DockPanel> is not statically readable");
                return;
            }
            var lastFills = !(fill.IsValue && IsOneOf(fill.Value, "False"));

            var row = owner.RowOf(panel);   // 見 Share 的 F12 說明
            var children = row?.Children ?? LayoutChildren(panel);
            var last = children.Count > 0 ? children[^1] : null;
            var childIndex = row is not null && row.Index.TryGetValue(child, out var at) ? at
                : children.FindIndex(c => ReferenceEquals(c, child));

            if (Dock(child) is not { } childHorizontal)
            {
                Block(WidthStatus.Unmeasurable, "DockPanel.Dock is not statically readable");
                return;
            }

            // WPF 依文件順序排：每個子元素拿到「前面的兄弟佔剩的」。
            // 預算模式（WholeRow）另外把後面靠左右的兄弟也扣掉，讓整排都留在畫面裡；
            // 靠上／靠下的子元素不受後面的兄弟影響（它們排在它下面）。
            var childFills = lastFills && ReferenceEquals(child, last);
            var onlyPreceding = owner.Sharing == RowSharing.Preceding || (!childHorizontal && !childFills);
            _rowShared = true;
            var groups = new Conditional(owner, child);
            var childVisible = row is null ? null : owner.VisibleWhen(child);

            for (var i = 0; i < children.Count; i++)
            {
                var sibling = children[i];
                if (ReferenceEquals(sibling, child)) continue;
                if (lastFills && ReferenceEquals(sibling, last)) continue;
                // 只算前面的兄弟時，後面的一個都不看（原本是逐一跳過，結果相同）
                if (onlyPreceding && i > childIndex) break;

                if ((row is null ? Dock(sibling) : row.Dock[i]) is not { } siblingHorizontal)
                {
                    Block(WidthStatus.Unmeasurable, "DockPanel.Dock is not statically readable");
                    return;
                }
                if (!siblingHorizontal) continue;

                if (row is not null)
                {
                    var visible = row.Visible[i];
                    if (Exclusive(visible, childVisible)) continue;
                    if (owner.RowDesired(row, i, depth + 1) is { } rw)
                    {
                        _deductions += groups.Add(visible, rw);
                        continue;
                    }
                    if (UpperOnly(row, i, $"shares the width of a <DockPanel> with <{sibling.Name.LocalName}>, whose width is not statically knowable", groups)) continue;
                    return;
                }

                if (owner.MutuallyExclusive(sibling, child)) continue;

                if (owner.MeasureDesired(sibling, depth + 1) is { } w)
                {
                    _deductions += groups.Add(sibling, w);
                    continue;
                }

                if (UpperOnly(sibling, $"shares the width of a <DockPanel> with <{sibling.Name.LocalName}>, whose width is not statically knowable", groups)) continue;
                return;
            }
            _deductions += groups.Widest();
        }

        /// <summary>DockPanel.Dock 是不是左右（佔水平空間）；寫成標記延伸讀不出來時 null。</summary>
        internal static bool? Dock(XElement e)
        {
            var dock = e.Attribute("DockPanel.Dock")?.Value.Trim();
            if (dock is null) return true;                       // 預設 Left
            if (dock.StartsWith('{')) return null;
            return IsOneOf(dock, "Left", "Right");
        }
    }

    /// <summary>
    /// 兩個元素不會同時看得見：Visibility 綁同一個來源、轉換器的意思相反（宣告在 visibilityConverters，或是 WPF 內建的
    /// BooleanToVisibilityConverter）。兩邊都沒有自己的 DataContext；有 ConverterParameter 的不算（意思可能被參數改掉）。
    /// </summary>
    internal bool MutuallyExclusive(XElement a, XElement b)
    {
        if (VisibleWhen(a) is not { } va || VisibleWhen(b) is not { } vb) return false;
        return va.Source == vb.Source && va.WhenTrue != vb.WhenTrue;
    }

    /// <summary>元素的 Visibility 綁在哪個來源、true 還是 false 時看得見。自己有 DataContext 的不算（綁的來源不一樣）。</summary>
    /// <remarks>
    /// ⚠ 資安稽核 F43：同一排的每個位置都會對每個兄弟問兩三次，每次又往上翻遍所有資源 —— 備忘到元素上
    ///   （只讀元素自己的屬性、往上的資源與建構時定的 VisibilityConverters，文件樹在一次 Rescan 裡不變）。
    /// </remarks>
    internal (string Source, bool WhenTrue)? VisibleWhen(XElement e)
    {
        if (!Cacheable(e)) return VisibleWhenCore(e);
        if (_visibleWhen.TryGetValue(e, out var known)) return known;
        var found = VisibleWhenCore(e);
        _visibleWhen[e] = found;
        return found;
    }

    private readonly Dictionary<XElement, (string Source, bool WhenTrue)?> _visibleWhen = [];

    private (string Source, bool WhenTrue)? VisibleWhenCore(XElement e)
    {
        if (e.Attribute("DataContext") is not null) return null;
        var raw = e.Attribute("Visibility")?.Value.Trim();
        if (raw is null || !raw.StartsWith("{Binding", StringComparison.Ordinal) || !raw.EndsWith('}')) return null;
        var body = raw["{Binding".Length..^1].Trim();
        var parts = new List<string>();
        var depth = 0; var start = 0;
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '{') depth++;
            else if (body[i] == '}') depth--;
            else if (body[i] == ',' && depth == 0) { parts.Add(body[start..i].Trim()); start = i + 1; }
        }
        parts.Add(body[start..].Trim());

        string? converter = null;
        var source = new List<string>();
        foreach (var part in parts.Where(p => p.Length > 0))
        {
            var eq = part.IndexOf('=');
            var name = eq < 0 ? "Path" : part[..eq].Trim();
            var value = eq < 0 ? part : part[(eq + 1)..].Trim();
            switch (name)
            {
                case "Converter":
                    if (ConverterKey(value) is not { } key) return null;
                    converter = key;
                    break;
                case "ConverterParameter" or "ConverterCulture" or "FallbackValue" or "TargetNullValue": return null;
                case "Mode" or "UpdateSourceTrigger" or "NotifyOnSourceUpdated" or "NotifyOnTargetUpdated" or "IsAsync": break;
                default: source.Add(name + "=" + value); break;
            }
        }
        if (converter is null) return null;
        bool? whenTrue = VisibilityConverters.TryGetValue(converter, out var declared) ? declared
            : IsBuiltinBooleanToVisibility(e, converter) ? true : null;
        return whenTrue is { } w ? (string.Join(";", source.Order(StringComparer.Ordinal)), w) : null;
    }

    /// <summary>
    /// <c>{StaticResource Key}</c>／<c>{DynamicResource Key}</c> 的 Key（頭尾空白去掉）；不是這種寫法回 null。
    ///
    /// ⚠ 資安稽核 F31：原本的樣式是 <c>^\{(?:Static|Dynamic)Resource\s+([^}]+)\}$</c>。\s+ 與 [^}]+ 都吃得下空白，
    ///   「{StaticResource」後面接一百萬個空白、沒有右括號時，引擎要在每個切點重試一次 —— n² 的回溯。
    ///   改成只吃**一個**空白：接受的字串完全相同（第一個空白之後到右括號之前全歸到鍵裡），
    ///   而原本的鍵本來就要 Trim —— 原樣式 greedy 的 \s+ 把開頭的空白吃掉、新樣式把它留在鍵裡，Trim 之後一樣。
    ///   全是空白時兩邊都是空字串。LayoutGrowthTests 對幾十萬個短字串逐一比對過新舊兩個樣式。
    /// </summary>
    internal static string? ConverterKey(string value)
    {
        var m = ConverterPattern.Match(value);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    private static readonly System.Text.RegularExpressions.Regex ConverterPattern =
        new(@"^\{(?:Static|Dynamic)Resource\s([^}]+)\}$");

    /// <summary>從這個元素往上找得到的資源裡，這個鍵是不是 WPF 內建的 BooleanToVisibilityConverter（true 時看得見）。</summary>
    private bool IsBuiltinBooleanToVisibility(XElement from, string key)
    {
        foreach (var holder in from.AncestorsAndSelf().SelectMany(a => a.Elements()).Where(e => e.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal)))
            if (FirstWithKey(holder, key) is { } entry)
                return ChromeTable.IsWpf(entry, "BooleanToVisibilityConverter");
        return false;
    }

    private static readonly XName XKey = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");

    /// <summary>
    /// 資源區塊裡（含巢狀的，依文件順序）第一個 x:Key 等於 key 的元素。
    /// ⚠ 資安稽核 F43：每個區塊建一次「鍵 → 第一個元素」的表，不是每問一次就把整個區塊掃一遍；
    ///   TryAdd 留第一個，跟原本「掃到第一個就回」是同一個答案。
    /// </summary>
    private XElement? FirstWithKey(XElement holder, string key)
    {
        if (!Cacheable(holder))
            return holder.Descendants().FirstOrDefault(entry => (string?)entry.Attribute(XKey) == key);

        if (!_resourceKeys.TryGetValue(holder, out var index))
        {
            index = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (var entry in holder.Descendants())
                if ((string?)entry.Attribute(XKey) is { } k) index.TryAdd(k, entry);
            _resourceKeys[holder] = index;
        }
        return index.GetValueOrDefault(key);
    }

    private readonly Dictionary<XElement, Dictionary<string, XElement>> _resourceKeys = [];

    private static AvailableWidth Blocked(WidthStatus status, string reason) =>
        AvailableWidth.NotKnown(status, reason);

    /// <summary>量兄弟元素時查了幾次在地化字串。寬度用到它們的位置要標出來。</summary>
    private int ResourceLookups => (_measurer as ElementMeasurer)?.ResourceLookups ?? 0;

    internal static string? ThemeOf(XElement el) => el.Document?.Annotation<ExternalTheme>()?.Name;

    internal static List<XElement> LayoutChildren(XElement element)
    {
        var list = new List<XElement>();
        foreach (var e in element.Elements())
        {
            var name = e.Name.LocalName;
            if (!name.Contains('.', StringComparison.Ordinal)) { list.Add(e); continue; }

            // <Grid.Children>／<ItemsControl.Items> 裡的才是子元素；其他屬性元素（Resources、ColumnDefinitions）不是
            var prop = name[(name.LastIndexOf('.') + 1)..];
            if (prop is "Children" or "Items" or "Content" or "Child")
                list.AddRange(e.Elements().Where(x => !x.Name.LocalName.Contains('.', StringComparison.Ordinal)));
        }
        return list;
    }

    private sealed record TypedHost(XElement? Host, string? Why);

    /// <summary>
    /// 依型別、沒有 key 的 DataTemplate（<c>&lt;DataTemplate DataType="{x:Type vm:HomeViewModel}"&gt;</c>）會畫在哪裡。
    ///
    /// ⚠ 回報 5（ZeroCel 工作室版）：五個頁面都是 Window.Resources 裡依型別的 DataTemplate 放進
    ///   <c>&lt;ContentControl Content="{Binding CurrentPage}"/&gt;</c>，工具走到 DataTemplate 就停 —— 128 處裡 89 處
    ///   擋住或沒查，解析度 44.2%（0.2.0 時 100%，那時還不管範本）。
    /// 宣告它的資源範圍裡，Content 是綁定、自己沒有 ContentTemplate／Selector 的元素，與 ItemsSource 是綁定、沒有 ItemTemplate 的清單，
    /// 都可能用到它。**只有一個、而且是 ContentControl／ContentPresenter** 時就是它的位置（LayoutOracle --wrap「typed template:」）；
    /// 好幾個或一個都沒有：照舊是「在範本裡」，原因寫出找到幾個。App 層級的（整個 App 都可能用到）不找。
    /// Host 為 null 且 Why 為 null：不是依型別的 DataTemplate。
    /// </summary>
    internal (XElement? Host, string? Why) TypedTemplateHost(XElement template)
    {
        if (template.Annotation<TypedHost>() is { } cached) return (cached.Host, cached.Why);
        var found = FindTypedTemplateHost(template);
        template.AddAnnotation(new TypedHost(found.Host, found.Why));
        return found;
    }

    private (XElement? Host, string? Why) FindTypedTemplateHost(XElement template)
    {
        var x = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        if (template.Attribute("DataType") is null || template.Attribute(x + "Key") is not null) return (null, null);

        var resources = template.Ancestors().FirstOrDefault(a => a.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal));
        if (resources?.Parent is not { } scope)
            return (null, "a DataTemplate by DataType outside a window or control's own Resources can be drawn anywhere in the app");
        if (template.Ancestors().TakeWhile(a => !ReferenceEquals(a, resources)).Any(a => a.Name.LocalName != "ResourceDictionary"))
            return (null, null);

        var (hosts, others) = TypedTemplateCandidates(scope);

        if (hosts.Count == 1 && others == 0) return (hosts[0], null);
        var count = hosts.Count + others;
        return (null, count == 0
            ? $"no element in <{scope.Name.LocalName}> shows a bound Content without its own template, so where it is drawn is not known"
            : $"{count} elements in <{scope.Name.LocalName}> could draw this DataTemplate by DataType, so where it is drawn is not known");
    }

    /// <summary>
    /// 資源範圍裡可能畫出依型別 DataTemplate 的元素：ContentControl／ContentPresenter（hosts）與其他（others）。
    /// 跟哪一個範本無關 —— 同一個範圍裡的範本共用一次的答案。
    ///
    /// ⚠ 資安稽核 F30：原本每個範本各掃一次整個範圍，每個元素又往上走到範圍頂端（T 個範本 × N 個元素 × 深度）。
    ///   現在一個範圍只走一次，邊走邊記「是不是已經在別的資源或範本裡」。判定逐條跟原本相同：
    ///   範圍裡的元素，只要它和範圍之間（不含兩端）有一層是 *.Resources 或範本宿主就不算；
    ///   範圍自己則要看它**所有**祖先（原本的 TakeWhile 在範圍自己身上停不下來，一路走到根）。
    /// </summary>
    private (List<XElement> Hosts, int Others) TypedTemplateCandidates(XElement scope)
    {
        if (_typedCandidates.TryGetValue(scope, out var known)) return known;

        static bool Bound(string? v) => v is not null && v.TrimStart().StartsWith("{Binding", StringComparison.Ordinal);
        bool NotSet(XElement e, string property) => !HasProperty(e, property) && _styles.ResolveEx(e, property, inheritable: false).Kind == ResolveKind.NotSet;
        static bool Encloses(XElement a) => a.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal) || TemplateHosts.Contains(a.Name.LocalName);

        var hosts = new List<XElement>();
        var others = 0;

        // 依文件順序（前序）走；Encloses 的元素自己照常判斷，只是它底下的都不算
        var stack = new Stack<(XElement Element, bool Excluded)>();
        stack.Push((scope, scope.Ancestors().Any(Encloses)));   // 範本寫在宿主自己的 Resources 裡（Kindling 的 MainWindow）也算
        while (stack.Count > 0)
        {
            var (e, excluded) = stack.Pop();
            if (!excluded)   // 別的資源、別的範本裡的不算（它們自己的範圍另外找）
            {
                if (Bound(e.Attribute("Content")?.Value) && NotSet(e, "ContentTemplate") && NotSet(e, "ContentTemplateSelector"))
                {
                    if (e.Name.LocalName is "ContentControl" or "ContentPresenter" && ChromeTable.IsWpf(e)) hosts.Add(e);
                    else others++;
                }
                else if (Bound(e.Attribute("ItemsSource")?.Value) && NotSet(e, "ItemTemplate") && NotSet(e, "ItemTemplateSelector"))
                {
                    others++;
                }
            }

            // 子元素：範圍自己不管有沒有被包住，它和子元素之間沒有別層；其他元素是 Encloses 就把底下全部排除
            var childExcluded = ReferenceEquals(e, scope) ? false : excluded || Encloses(e);
            for (var child = e.LastNode; child is not null; child = child.PreviousNode)
                if (child is XElement c) stack.Push((c, childExcluded));
        }

        var result = (hosts, others);
        if (Cacheable(scope)) _typedCandidates[scope] = result;
        return result;
    }

    private readonly Dictionary<XElement, (List<XElement> Hosts, int Others)> _typedCandidates = [];

    private static bool HasProperty(XElement el, string property) =>
        el.Attribute(property) is not null
        || el.Elements().Any(e => e.Name.LocalName.EndsWith("." + property, StringComparison.Ordinal));

    private static bool HasCustomItemsPanel(XElement el) => HasProperty(el, "ItemsPanel");

    // ───────────────────────── 不受外層約束的宿主 ─────────────────────────

    /// <summary>
    /// 這個元素是 <c>popupMaxWidth</c> 管得到的那種快顯宿主嗎？
    /// ⚠ 要跟 <see cref="ContentSizedReason"/> 第一條的清單一致：那一條還會收 ToolBar 與縮放，
    /// 而那兩種**不是**宣告一個上界就查得了的 —— 對它們說「宣告 popupMaxWidth」是錯的指路。
    /// </summary>
    private static bool IsPopupHost(string local) =>
        EndsWithAny(local, "ContextMenu", "ToolTip", "Popup", "MenuItem") || local == "Menu";

    /// <summary>
    /// 這個元素的內容不受外層寬度約束（快顯、依內容決定大小、縮放）。回傳原因；不是的話回 null。
    /// </summary>
    private static string? ContentSizedReason(XElement el)
    {
        var local = el.Name.LocalName;

        if (EndsWithAny(local, "ContextMenu", "ToolTip", "Popup", "MenuItem") || local == "Menu")
            return $"content-sized host <{local}>";

        // 工具列放不下的項目會收進溢位選單，不是被裁
        if (EndsWithAny(local, "ToolBar", "ToolBarTray"))
            return $"<{local}> moves items that do not fit into its overflow menu";

        if (!ChromeTable.IsWpf(el)) return null;

        return local switch
        {
            // LayoutOracle 實測：Canvas 不約束也不裁切子元素；Viewbox 把內容縮小到放得下
            "Canvas" => "<Canvas> neither constrains nor clips its children",
            "Viewbox" => "<Viewbox> scales its content to fit instead of clipping it",
            _ => null,
        };
    }

    // ───────────────────────── 上界 ─────────────────────────

    private enum BoundKind { None, Value, SizesToContent, Unreadable }

    private readonly record struct BoundResult(BoundKind Kind, double Px, string Which, bool Definitive, string Why);

    /// <summary>
    /// 這個元素自己的寬度上界：<c>Width</c> 與 <c>MaxWidth</c> 取小的。
    ///
    /// ⚠ <c>SizeToContent</c> 讓 <c>Width</c> 失效（視窗依內容決定寬度，Width 只是初始值），
    ///   但 <c>MaxWidth</c> 仍然是硬上界。兩者都沒有時視窗會長到裝得下文字 —— 沒有上界。
    /// ⚠ 讀不出來的 Width／MaxWidth **不是「沒有上界」**：跳過它去用外層更寬的上界，
    ///   會算出偏大的數字。
    /// ⚠ 只有 MaxWidth 時它不是「確定的寬度」，只是天花板 —— 見類別說明。
    /// </summary>
    private BoundResult WidthBound(XElement el)
    {
        var local = el.Name.LocalName;
        var sizeToContent = IsSizeToContentWidth(el);

        double? w = null, m = null;
        var widthLabel = "Width";

        if (!sizeToContent)
        {
            var width = _styles.ResolveEx(el, "Width", inheritable: false);
            if (width.IsUnreadable)
                return new(BoundKind.Unreadable, 0, "", false, $"Width of <{local}> is not statically readable ({width.Why})");
            if (width.IsValue)
            {
                if (TryLength(width.Value, out var wv)) w = wv;
                else if (width.Value!.Trim() is "0" or "0.0")
                {
                    // 寬度 0 的容器是收起來的面板。展開的寬度寫在同一份檔案的動畫裡時，就讀得到
                    var (opened, why) = OpenedWidth(el);
                    if (opened is not { } ow)
                        return new(BoundKind.Unreadable, 0, "", false, why ?? $"<{local}> has Width=\"0\" (a collapsed panel; its run-time width is set elsewhere)");
                    w = ow;
                    widthLabel = "Width (opened by a storyboard)";
                }
                else if (!IsAutoLength(width.Value!))
                    return new(BoundKind.Unreadable, 0, "", false, $"Width=\"{width.Value}\" on <{local}> is not a length this tool can read");
            }
        }

        var max = _styles.ResolveEx(el, "MaxWidth", inheritable: false);
        if (max.IsUnreadable)
            return new(BoundKind.Unreadable, 0, "", false, $"MaxWidth of <{local}> is not statically readable ({max.Why})");
        if (max.IsValue)
        {
            if (TryLength(max.Value, out var mv)) m = mv;
            else if (!IsInfiniteLength(max.Value!))
                return new(BoundKind.Unreadable, 0, "", false, $"MaxWidth=\"{max.Value}\" on <{local}> is not a length this tool can read");
        }

        if (sizeToContent && m is null)
            return new(BoundKind.SizesToContent, 0, "", false, $"<{local}> sizes to its content");

        // 使用者開了「視窗用 MinWidth 當上界」：可以縮小的視窗，Width 只是初始大小，使用者能把它縮到 MinWidth。
        // 回報 2 §3-2（ZeroCel 主視窗 Width=1280 MinWidth=800）。只在 MinWidth 是字面數字、而且視窗真的能縮時換；
        // 讀不出來的 MinWidth 不猜、也不當成沒設（維持用 Width）—— 這條是使用者宣告的最壞情況，不是量到的事實。
        if (AssumeWindowMinWidth && !sizeToContent && IsWindow(el) && w is { } initial)
        {
            var resize = _styles.ResolveEx(el, "ResizeMode", inheritable: false);
            var resizable = !(resize.IsValue && IsOneOf(resize.Value, "NoResize", "CanMinimize"));
            var minWidth = _styles.ResolveEx(el, "MinWidth", inheritable: false);
            if (resizable && minWidth.IsValue && TryLength(minWidth.Value, out var minPx) && minPx > 0 && minPx < initial)
            {
                w = minPx;
                widthLabel = "MinWidth (assumed: the window can be resized down to it; assumeWindowMinWidth)";
            }
        }

        return (w, m) switch
        {
            // Width 會被 MaxWidth 夾住，兩者都在時寬度是確定的
            ({ } a, { } b) => a <= b ? new(BoundKind.Value, a, widthLabel, true, "") : new(BoundKind.Value, b, "MaxWidth", true, ""),
            ({ } a, null) => new(BoundKind.Value, a, widthLabel, true, ""),
            (null, { } b) => new(BoundKind.Value, b, "MaxWidth", false, ""),
            _ => default,
        };
    }

    /// <summary>
    /// 收起來（Width="0"）的面板展開後有多寬：同一份檔案裡、以這個元素為目標、改 Width 或 MaxWidth 的
    /// DoubleAnimation，取**最小的非 0 字面 To**。
    ///
    /// 實查 ScreenToGif 的編輯器：右側的動作面板寫 Width="0"，ShowPanelStoryboard 把它開到 280、
    /// ShowExtendedPanelStoryboard 開到更寬；程式碼只負責啟動這兩個動畫，從不自己設寬度。
    /// 取最小的：用比較寬的那個開的面板，工具只會少算、不會多算。
    /// 任何一個 To 不是字面數字（綁定、只寫 By、關鍵畫格）→ 不知道。
    /// ⚠ 程式碼裡直接設寬度的情形看不到 —— 那是靜態分析的極限，報告會註明寬度來自動畫。
    /// </summary>
    private (double? Px, string? Why) OpenedWidth(XElement el)
    {
        var name = (string?)el.Attribute(XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name") ?? (string?)el.Attribute("Name");
        if (name is null) return (null, null);
        // ⚠ 不用 el.Document：check 每個語言重新排版時的元素不一定掛在文件上，第一版因此在 check 裡默默量不到
        var root = el.AncestorsAndSelf().Last();

        // ⚠ 資安稽核 F8：原本每次都把整份文件掃一遍，而 WidthBound 在每個位置的每一層祖先都會問 ——
        //   幾百層同名的 Width="0" 面板加上幾萬個位置就是幾千億次走訪。答案只取決於「這份文件、這個名字」：
        //   一份文件建一次「名字 → 依文件順序的動畫」，一個名字的結果算一次（訊息裡的元素名在外面才填）。
        var (px, problem, animation) = Cacheable(root)
            ? OpenedBy(root, name)
            : OpenedByCore(root.Descendants().Where(a => (string?)a.Attribute("Storyboard.TargetName") == name));
        return problem switch
        {
            OpenProblem.NotDouble => (null, $"<{el.Name.LocalName}> has Width=\"0\" and is opened by a {animation}, whose widths this tool does not read"),
            OpenProblem.NoLiteralTo => (null, $"<{el.Name.LocalName}> has Width=\"0\" and the storyboard that opens it has no literal To"),
            _ => (px, null),
        };
    }

    private enum OpenProblem { None, NotDouble, NoLiteralTo }

    private readonly Dictionary<XElement, Dictionary<string, List<XElement>>> _animationsByTarget = [];
    private readonly Dictionary<(XElement Root, string Name), (double? Px, OpenProblem Problem, string? Animation)> _opened = [];

    private (double? Px, OpenProblem Problem, string? Animation) OpenedBy(XElement root, string name)
    {
        if (_opened.TryGetValue((root, name), out var known)) return known;
        if (!_animationsByTarget.TryGetValue(root, out var byTarget))
        {
            byTarget = new Dictionary<string, List<XElement>>(StringComparer.Ordinal);
            foreach (var anim in root.Descendants())
                if (anim.Name.LocalName.Contains("Animation", StringComparison.Ordinal) && (string?)anim.Attribute("Storyboard.TargetName") is { } target)
                {
                    if (!byTarget.TryGetValue(target, out var list)) byTarget[target] = list = [];
                    list.Add(anim);
                }
            _animationsByTarget[root] = byTarget;
        }
        var found = OpenedByCore(byTarget.GetValueOrDefault(name) ?? []);
        _opened[(root, name)] = found;
        return found;
    }

    /// <summary>以某個名字為目標的元素（依文件順序）裡，改 Width／MaxWidth 的動畫開到多寬。</summary>
    private static (double? Px, OpenProblem Problem, string? Animation) OpenedByCore(IEnumerable<XElement> targeting)
    {
        double? smallest = null;
        foreach (var anim in targeting)
        {
            var local = anim.Name.LocalName;
            if (!local.Contains("Animation", StringComparison.Ordinal)) continue;
            var path = ((string?)anim.Attribute("Storyboard.TargetProperty") ?? "").Trim().Trim('(', ')');
            var prop = path[(path.LastIndexOf('.') + 1)..];
            if (prop is not ("Width" or "MaxWidth")) continue;

            if (local != "DoubleAnimation") return (null, OpenProblem.NotDouble, local);
            var to = (string?)anim.Attribute("To");
            if (to?.Trim() is "0" or "0.0") continue;   // 關起來的動畫
            if (to is null || !TryLength(to, out var px)) return (null, OpenProblem.NoLiteralTo, null);
            if (px > 0 && (smallest is null || px < smallest)) smallest = px;
        }
        return (smallest, OpenProblem.None, null);
    }

    private static bool IsAutoLength(string v) =>
        v.Trim().Equals("Auto", StringComparison.OrdinalIgnoreCase) || v.Trim().Equals("NaN", StringComparison.OrdinalIgnoreCase);

    private static bool IsInfiniteLength(string v) =>
        v.Trim().Equals("Infinity", StringComparison.OrdinalIgnoreCase) || IsAutoLength(v);

    /// <summary>SizeToContent="Width" 或 "WidthAndHeight"。</summary>
    private static bool IsSizeToContentWidth(XElement el)
    {
        var v = el.Attribute("SizeToContent")?.Value?.Trim();
        return v is not null &&
               (v.Equals("Width", StringComparison.OrdinalIgnoreCase) ||
                v.Equals("WidthAndHeight", StringComparison.OrdinalIgnoreCase) ||
                v.StartsWith('{'));   // 綁定的 SizeToContent：不知道，當成會依內容決定（不宣稱有上界）
    }

    // ───────────────────────── 欄標題 ─────────────────────────

    /// <summary>欄元素（DataGrid*Column、GridViewColumn）對應的標題控制項。不是欄就回 null。</summary>
    internal static string? ColumnHeaderKey(string local) =>
        local.EndsWith("GridViewColumn", StringComparison.Ordinal) ? "GridViewColumnHeader"
        : local.Contains("DataGrid", StringComparison.Ordinal) && local.EndsWith("Column", StringComparison.Ordinal)
            ? "DataGridColumnHeader"
            : null;

    /// <summary>
    /// 欄標題的可用寬度 = 欄自己的 <c>Width</c> − 標題控制項的內距。跟清單多寬無關。
    ///
    /// - 沒寫 Width／<c>Auto</c>／<c>SizeToHeader</c>：欄會跟著標題長大 → 沒有上界
    /// - <c>*</c>／<c>SizeToCells</c>：寬度取決於別的欄或儲存格內容 → 量不到
    /// </summary>
    private AvailableWidth ResolveColumnHeader(XElement column, string headerKey, int depth)
    {
        var local = column.Name.LocalName;
        var theme = ThemeOf(column);

        if (column.Ancestors().FirstOrDefault(a => TemplateHosts.Contains(a.Name.LocalName)) is { } host)
            return Blocked(WidthStatus.InTemplate, $"inside <{host.Name.LocalName}>");

        double? bound = null;
        var which = "Width";
        var assumedBar = false;

        var width = _styles.ResolveEx(column, "Width", inheritable: false);
        if (width.IsUnreadable)
            return Blocked(WidthStatus.Unmeasurable, $"Width of <{local}> is not statically readable ({width.Why})");
        if (width.IsValue)
        {
            var v = width.Value!.Trim();
            if (TryLength(v, out var px)) bound = px;
            else if (v.EndsWith('*') && headerKey == "DataGridColumnHeader")
            {
                // 星號欄：從 DataGrid 的寬度分（LayoutOracle「star column」實測）
                var star = StarColumnWidth(column, depth);
                if (star.Width is not { } starPx) return Blocked(star.Status, star.Why);
                bound = starPx;
                which = $"Width=\"{v}\" (the DataGrid's width minus its other columns)";
                assumedBar = star.AssumedBar;
            }
            else if (!(IsAutoLength(v) || v.Equals("SizeToHeader", StringComparison.OrdinalIgnoreCase)))
                return Blocked(WidthStatus.Unmeasurable,
                    $"Width=\"{v}\" on <{local}> depends on the other columns or on cell content");
        }

        var max = _styles.ResolveEx(column, "MaxWidth", inheritable: false);
        if (max.IsUnreadable)
            return Blocked(WidthStatus.Unmeasurable, $"MaxWidth of <{local}> is not statically readable ({max.Why})");
        if (max.IsValue && TryLength(max.Value, out var maxPx) && (bound is null || maxPx < bound))
        {
            bound = maxPx;
            which = "MaxWidth";
        }

        if (bound is not { } boundPx)
            return Blocked(WidthStatus.NoDeclaredLimit, $"<{local}> sizes to its header");

        // 標題控制項的樣式被換掉 → 表裡的內距不適用
        if (HeaderRestyled(column, headerKey) is { } restyled)
            return Blocked(WidthStatus.Unmeasurable, $"chrome of <{headerKey}> is unknown: {restyled}");

        if (_chrome.HeaderChrome(headerKey, ChromeTable.IsWpf(column), theme) is not { } chrome)
            return Blocked(WidthStatus.Unmeasurable,
                $"chrome of <{headerKey}> is unknown: " +
                (theme is not null ? $"the external theme {theme} restyles it" : "there is no chrome data for it"));

        var (stylePadding, styleBlocks) = ImplicitHeaderStyle(column, headerKey);
        if (styleBlocks is not null)
            return Blocked(WidthStatus.Unmeasurable, $"chrome of <{headerKey}> is unknown: {styleBlocks}");
        if (stylePadding is { } padding) chrome = padding;

        var available = boundPx - chrome;
        return available > 0
            ? new AvailableWidth(WidthStatus.Known, available, $"{which}={boundPx:G} on <{local}>", LineOf(column), true,
                $"minus {chrome:F1} DIP of column header chrome" +
                (assumedBar ? $", assuming the DataGrid shows a vertical scroll bar ({_chrome.ScrollBarWidth:F1} DIP)" : ""))
            { AssumedScrollBar = assumedBar }
            : Blocked(WidthStatus.Unmeasurable, $"header chrome ({chrome:F1}) exceeds the column width ({boundPx:F1})");
    }

    /// <summary>
    /// DataGrid 星號欄的寬度（LayoutOracle「star column」實測，WPF 預設範本）：
    /// DataGrid 的外框 − BorderThickness（預設左右各 1）− 垂直捲軸（沒關掉就假設在）= 欄可用的寬；
    /// 扣掉其他欄之後依星號權重分，MinWidth／MaxWidth 夾住後重分（跟 Grid 的星號欄同一套）。
    /// 其他欄只接受固定寬與星號欄；依內容長的欄（Auto、SizeToCells、SizeToHeader）寬度到執行期才知道 → 不知道。
    /// 有列標題（HeadersVisibility 不是 Column／None）、換了範本、外部佈景、Padding：不知道。
    /// </summary>
    /// <param name="depth">呼叫端的遞迴深度。⚠ 資安稽核 F32：以前這裡固定用 1 去解 DataGrid 的外框，
    ///   UserControl 放在自己 DataGrid 的星號欄標題裡時，深度在 1 與 2 之間來回、上限永遠碰不到，一路遞迴到堆疊溢位
    ///   （StackOverflowException 接不住，整個掃描直接死掉）。現在帶著呼叫端的深度往下：
    ///   從位置本身（深度 0）來的跟以前一模一樣是 1，循環的放置關係碰到上限就是「巢狀太深、量不到」。</param>
    private (double? Width, WidthStatus Status, string Why, bool AssumedBar) StarColumnWidth(XElement column, int depth)
    {
        var holder = column.Parent;
        var grid = holder?.Parent;
        if (holder is null || grid is null || holder.Name.LocalName != "DataGrid.Columns" || !ChromeTable.IsWpf(grid, "DataGrid"))
            return (null, WidthStatus.Unmeasurable, "a star column outside <DataGrid.Columns>", false);

        // ⚠ 資安稽核 F27：每個星號欄的標題都把整個 DataGrid 的欄重讀一遍、重分一次星號（n 個標題就是 n² 次樣式解析）。
        //   分出來的整組欄寬跟問的是哪一欄無關 —— 只有一個例外：問的那一欄自己是 Collapsed 時它照樣算進去
        //  （其他 Collapsed 的欄跳過），這種欄不走備忘。
        var visibility = _styles.ResolveEx(column, "Visibility", inheritable: false);
        var split = (visibility.IsValue && IsOneOf(visibility.Value, "Collapsed")) || !Cacheable(holder)
            ? SplitStarColumns(holder, grid, column, depth)
            : Memo(_starSplits, (holder, depth, _templateDepth), () => SplitStarColumns(holder, grid, null, depth));
        if (split.Widths is not { } widths || split.Index is not { } columnIndex)
            return (null, split.Status, split.Why, false);
        if (!columnIndex.TryGetValue(column, out var index))
            return (null, WidthStatus.Unmeasurable, "the column is not in its DataGrid's columns", false);
        return (widths[index], WidthStatus.Known, "", split.AssumedBar);
    }

    /// <summary>DataGrid 的欄分出來的寬度。<see cref="Widths"/> 為 null 時 Status／Why 是原因。陣列不能改（可能在備忘裡）。</summary>
    private sealed record StarSplit(double[]? Widths, Dictionary<XElement, int>? Index, WidthStatus Status, string Why, bool AssumedBar);

    private readonly Dictionary<(XElement Holder, int Depth, int TemplateDepth), Memoized<StarSplit>> _starSplits = [];

    /// <param name="column">Collapsed 也照樣算進去的那一欄；null = 所有 Collapsed 的欄都跳過。</param>
    private StarSplit SplitStarColumns(XElement holder, XElement grid, XElement? column, int depth)
    {
        static StarSplit No(WidthStatus status, string why) => new(null, null, status, why, false);

        if (ThemeOf(grid) is { } theme)
            return No(WidthStatus.Unmeasurable, $"the external theme {theme} restyles <DataGrid>");
        if (_styles.TemplateOf(grid).Kind != TemplateKind.Default)
            return No(WidthStatus.Unmeasurable, "the DataGrid's template is replaced, so its column area is unknown");

        var headers = _styles.ResolveEx(grid, "HeadersVisibility", inheritable: false);
        if (!headers.IsValue || !IsOneOf(headers.Value, "Column", "None"))
            return No(WidthStatus.Unmeasurable, "the DataGrid shows row headers, whose width is not modelled");
        var padding = Thickness(grid, "Padding");
        if (padding.Blocked is not null || padding.Sum != 0)
            return No(WidthStatus.Unmeasurable, "the DataGrid sets a Padding");
        var border = Thickness(grid, "BorderThickness");
        if (border.Blocked is { } borderWhy) return No(WidthStatus.Unmeasurable, borderWhy);

        var bar = _styles.ResolveEx(grid, "ScrollViewer.VerticalScrollBarVisibility", inheritable: false);
        var assumedBar = !(bar.IsValue && IsOneOf(bar.Value, "Disabled", "Hidden"));

        var outer = OuterWidth(grid, depth + 1);
        if (outer.Status != WidthStatus.Known)
            return No(outer.Status == WidthStatus.NoDeclaredLimit ? WidthStatus.NoDeclaredLimit : WidthStatus.Unmeasurable,
                outer.Status == WidthStatus.NoDeclaredLimit ? "the DataGrid sizes to its columns" : $"the DataGrid's own width is not known ({outer.Reason})");

        var specs = new List<ColumnSpec>();
        var index = new Dictionary<XElement, int>();
        foreach (var c in holder.Elements())
        {
            if (c.Name.LocalName.Contains('.', StringComparison.Ordinal)) continue;
            var visibility = _styles.ResolveEx(c, "Visibility", inheritable: false);
            if (visibility.IsValue && IsOneOf(visibility.Value, "Collapsed") && !ReferenceEquals(c, column)) continue;   // 綁定的：當成看得見（只會更窄）

            var w = _styles.ResolveEx(c, "Width", inheritable: false);
            var min = _styles.ResolveEx(c, "MinWidth", inheritable: false);
            var max = _styles.ResolveEx(c, "MaxWidth", inheritable: false);
            if (w.IsUnreadable || min.IsUnreadable || max.IsUnreadable)
                return No(WidthStatus.Unmeasurable, $"a width of another column (<{c.Name.LocalName}>) is not statically readable");
            double minPx = 0, maxPx = double.PositiveInfinity;
            if (min.IsValue && !TryLength(min.Value, out minPx))
                return No(WidthStatus.Unmeasurable, $"MinWidth=\"{min.Value}\" on <{c.Name.LocalName}> is not readable");
            if (max.IsValue && !TryLength(max.Value, out maxPx))
                return No(WidthStatus.Unmeasurable, $"MaxWidth=\"{max.Value}\" on <{c.Name.LocalName}> is not readable");

            var text = w.IsValue ? w.Value!.Trim() : "SizeToHeader";
            var spec = GridSolver.ParseLength(text, minPx, maxPx);
            // ⚠ 依儲存格內容長的欄（Auto／SizeToCells）：寬度取決於執行期的資料。拿 MaxWidth 當上限算得出一個「最壞情況」，
            //   但那會在來源語言報出只有資料夠長時才發生的溢出（QuillNest 的工作量模板實測冒出 1 筆）—— 維持不知道。
            if (spec.Kind == ColumnKind.Fixed || spec.Kind == ColumnKind.Star) specs.Add(spec);
            else return No(WidthStatus.Unmeasurable,
                $"another column (<{c.Name.LocalName}> Width=\"{text}\") sizes to its content, which only exists at run time");

            index[c] = specs.Count - 1;
        }

        var area = outer.Px - (border.IsSet ? border.Sum : DefaultDataGridBorder) - (assumedBar ? _chrome.ScrollBarWidth : 0);
        var widths = new double[specs.Count];
        for (var i = 0; i < specs.Count; i++)
            if (specs[i].Kind == ColumnKind.Fixed) widths[i] = GridSolver.Clamp(specs[i], specs[i].Value);
        GridSolver.DistributeStars(specs, widths, area);
        return new StarSplit(widths, index, WidthStatus.Known, "", assumedBar);
    }

    /// <summary>WPF 預設 DataGrid 的 BorderThickness（1）左右合計。</summary>
    private const double DefaultDataGridBorder = 2;

    private string? HeaderRestyled(XElement column, string headerKey)
    {
        foreach (var attr in (ReadOnlySpan<string>)["HeaderStyle", "HeaderTemplate", "HeaderContainerStyle", "HeaderTemplateSelector"])
            if (HasProperty(column, attr)) return $"the column sets {attr}";

        foreach (var ancestor in column.Ancestors())
        {
            var name = ancestor.Name.LocalName;
            if (name.Contains('.', StringComparison.Ordinal)) continue;

            foreach (var attr in (ReadOnlySpan<string>)["ColumnHeaderStyle", "ColumnHeaderContainerStyle", "ColumnHeaderTemplate"])
                if (HasProperty(ancestor, attr)) return $"<{name}> sets {attr}";

            if (EndsWithAny(name, "DataGrid", "ListView")) break;
        }

        return null;
    }

    /// <summary>
    /// 專案的隱含標題樣式沒換範本時，DataGridColumnHeader 的內距算得出來。
    /// 回傳 Padding 的左右和（樣式沒設 Padding、或設成全 0 時是 null = 用表裡的值）。
    ///
    /// LayoutOracle 實測（150 寬的欄）：預設範本（DataGridHeaderBorder）的 Padding 全是 0 時自己用 5,0,5,0，
    /// 表裡的 10 就是這個；Padding 只要有一邊不是 0 就照它的左右和（4,0 → 8、9,0,0,0 → 9、1,0,30,0 → 31）。
    /// BorderThickness 不影響寬度（6,0 照樣是 10）。
    ///
    /// ⚠ 第一版只要專案有隱含標題樣式就整個放棄：QuillNest 的 14 個欄標題都是這樣，
    ///   而它們的樣式只設了顏色、字型、Padding 與底線。
    /// 換了範本、設了 Margin 或寬度，或是 GridViewColumnHeader（沒有實測）→ 不知道。
    /// </summary>
    private (double? Padding, string? Blocks) ImplicitHeaderStyle(XElement column, string headerKey)
    {
        if (!_styles.HasImplicitStyle(column, headerKey)) return (null, null);
        if (headerKey != "DataGridColumnHeader") return (null, $"the project defines an implicit Style for {headerKey}");

        if (_styles.ImplicitStyleMaySetTemplate(column, headerKey))
            return (null, $"the project's implicit Style for {headerKey} replaces its template");

        foreach (var property in (ReadOnlySpan<string>)["ContentTemplate", "ContentTemplateSelector", "Margin", "Width", "MinWidth", "MaxWidth"])
            if (_styles.ImplicitSetter(column, headerKey, property).Kind != ResolveKind.NotSet)
                return (null, $"the project's implicit Style for {headerKey} sets {property}");

        var padding = _styles.ImplicitSetter(column, headerKey, "Padding");
        if (padding.IsUnreadable) return (null, $"Padding in the project's implicit Style for {headerKey} is not statically readable");
        if (!padding.IsValue) return (null, null);

        var (l, r, ok) = ParseThickness(padding.Value);
        if (!ok) return (null, $"Padding=\"{padding.Value}\" in the project's implicit Style for {headerKey} cannot be read");
        var allZero = padding.Value!.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            .All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n == 0);
        return (allZero ? null : l + r, null);
    }

    // ───────────────────────── 捲動 ─────────────────────────

    /// <summary>
    /// 明寫的 ScrollViewer 開了水平捲軸時，內容可以比視埠寬，文字不會被裁。
    /// 回傳 (true, 原因) = 可捲動；(null, 原因) = 讀不出來；(false, _) = 不是。
    ///
    /// ⚠ ScrollViewer 的 HorizontalScrollBarVisibility 預設是 **Disabled**，所以只有明寫
    ///   Auto／Visible 才算。（ListBox／ListView 相反，預設是 Auto —— 見 <see cref="ListItemBinding"/>。）
    /// </summary>
    private (bool? Scrolls, string Why) HorizontalScroll(XElement el)
    {
        var local = el.Name.LocalName;
        if (!local.EndsWith("ScrollViewer", StringComparison.Ordinal)) return (false, "");

        var v = _styles.ResolveEx(el, "HorizontalScrollBarVisibility", inheritable: false);
        if (v.IsUnreadable)
            return (null, $"HorizontalScrollBarVisibility of <{local}> is not statically readable");

        return v.IsValue && IsOneOf(v.Value, "Auto", "Visible")
            ? (true, $"<{local}> scrolls horizontally; text is not clipped")
            : (false, "");
    }

    private readonly record struct ListResult(double ScrollBar, string? Open, string? Blocked);

    /// <summary>
    /// ListBox／ListView／TreeView 的項目受不受清單寬度約束。
    ///
    /// ⚠ **預設不受。** WPF 實測：它們預設的水平捲軸可見性是 <c>Auto</c>，
    ///   項目內容 500 寬於清單 200 時出現水平捲軸（ExtentWidth 510、ViewportWidth 196），
    ///   **不是被裁**。只有明寫 <c>Disabled</c>／<c>Hidden</c> 時清單寬度才是硬上界。
    ///   第一版把清單寬度一律當硬上界，等於把「會出現捲軸」報成「會溢出」。
    ///
    /// 清單寬度有效時，垂直捲軸出不出現取決於執行期的項目數 —— **假設它在**
    /// （少算可用寬度只會誤報，多算會漏報），除非明寫 Disabled／Hidden。
    /// </summary>
    private ListResult ListItemBinding(XElement list)
    {
        var local = list.Name.LocalName;

        var h = _styles.ResolveEx(list, "ScrollViewer.HorizontalScrollBarVisibility", inheritable: false);
        if (h.IsUnreadable)
            return new(0, null, $"horizontal scrolling of <{local}> is not statically readable");

        if (!(h.IsValue && IsOneOf(h.Value, "Disabled", "Hidden")))
            return new(0,
                $"<{local}> scrolls horizontally by default, so items are not clipped " +
                "(set ScrollViewer.HorizontalScrollBarVisibility=\"Disabled\" to make its width bind)", null);

        var v = _styles.ResolveEx(list, "ScrollViewer.VerticalScrollBarVisibility", inheritable: false);
        if (v.IsUnreadable)
            return new(0, null, $"vertical scrolling of <{local}> is not statically readable");

        return v.IsValue && IsOneOf(v.Value, "Disabled", "Hidden")
            ? new(0, null, null)
            : new(_chrome.ScrollBarWidth, null, null);
    }

    // ───────────────────────── 內距與 chrome ─────────────────────────

    private readonly record struct InsetResult(double Inset, bool UsedChrome, bool AssumedScrollBar, string? Blocked)
    {
        /// <summary>
        /// Inset 裡**確定在內容右邊**的那一部分（右邊的 Padding、BorderThickness、範本裡內容右側的邊距）。
        /// 只在元素被外層裁掉、自己沒被縮窄時有意義（水平 StackPanel 用無限寬量子元素）：那時右邊這段在裁切線外，
        /// 不會擋到文字。讀不出來的部分一律當 0 —— 少原諒是保守的方向。
        /// </summary>
        public double Trailing { get; init; }
    }

    /// <summary>
    /// 元素「內部」吃掉的寬度：Padding、BorderThickness，加上控制項範本的 chrome。
    /// **不含 Margin** —— Margin 在 Width 外面。
    ///
    /// ⚠ chrome 表量的是 **WPF 內建控制項的預設範本**。不是內建的、範本被換掉的、
    ///   樣式來自專案外的，一律是「不知道」，不是「照舊用表」也不是「當成 0」。
    /// </summary>
    /// <summary>Aero2 的 Expander 標題在左右兩側時，箭頭那一列的寬（標題比它窄時，那一欄照它算；LayoutOracle「header H」：19 + 2 = 21）。</summary>
    private const double SideHeaderArrow = 19;

    private InsetResult InnerInset(XElement el, string? theme)
    {
        var local = el.Name.LocalName;
        var info = _chrome.Lookup(el.Name, theme);

        // 沒有範本的元素（面板、Border、TextBlock）：只有它自己明寫的 Padding／BorderThickness
        if (info.Kind == ChromeKind.NoTemplate)
        {
            double plain = 0, right = 0;
            foreach (var attr in (ReadOnlySpan<string>)["Padding", "BorderThickness"])
            {
                var t = Thickness(el, attr);
                if (t.Blocked is { } blocked) return new(0, false, false, blocked);
                plain += t.Sum;
                right += t.Right;
            }
            return new(plain, false, false, null) { Trailing = Math.Max(0, right) };
        }

        // ⚠ ComboBoxItem 的 chrome 只存在於**展開的下拉清單**裡。關起來的選取框是把項目的內容
        //   直接畫在 ComboBox 的 ContentPresenter 上，那個容器的內距不在場。
        //   「會不會被裁」問的正是關起來那個框，所以這裡不扣它。
        if (local.EndsWith("ComboBoxItem", StringComparison.Ordinal)
            && el.Parent?.Name.LocalName.EndsWith("ComboBox", StringComparison.Ordinal) == true)
            return new(0, false, false, null);

        var frame = 0.0;
        if (IsWindow(el))
        {
            var f = WindowFrame(el);
            if (f.Blocked is { } frameWhy) return new(0, false, false, frameWhy);
            frame = f.Sum;
        }

        // ⚠ 標籤列／標題放在左右兩側時會吃掉內容區的寬度，而那一欄多寬取決於標題文字。
        //   範本靠觸發器依位置重排，靜態讀範本只會看到預設（上方）的排法
        //   （CorpusRender 實測 Playnite 的 DatabaseFieldsManagerWindow：工具算 463、實際 294）。
        //   專案自己的範本：TemplateChrome 先套上 TabStripPlacement 的觸發器，標籤列變成 Auto 欄，
        //   由 ElementMeasurer 量（每個 TabItem 的標題 + 標題 chrome，取最寬）。LayoutOracle「side tabs」實測。
        //   WPF 的預設範本（Aero2，LayoutOracle「default tabs」實測）：標籤列 = 最寬的「標題 + 標籤的左右 Padding（預設 6+6）」+ 2
        //   （標籤列左邊或右邊的 2 px 邊距）；選取與否、標籤的 BorderThickness、標籤的 Margin 都不影響。內容區的內距照上方的排法。
        if (EndsWithAny(local, "TabControl"))
        {
            var placement = _styles.ResolveEx(el, "TabStripPlacement", inheritable: false);
            if (placement.IsUnreadable)
                return new(0, false, false, "TabStripPlacement of <TabControl> is not statically readable");
            if (placement.IsValue && IsOneOf(placement.Value, "Left", "Right"))
            {
                var tpl = _styles.TemplateOf(el);
                var custom = tpl.Kind == TemplateKind.Custom && !(tpl.Alternatives?.Any(a => a is null) ?? false);
                if (!custom)
                {
                    if (tpl.Kind != TemplateKind.Default || theme is not null || !ChromeTable.IsWpf(el))
                        return new(0, false, false, "the tab strip of <TabControl> is placed beside the content, in a template XamlFit cannot rearrange");
                    if ((_measurer as ElementMeasurer)?.SideTabItems(el, 0) is not { } items)
                        return new(0, false, false, "the tab strip of <TabControl> is placed beside the content, and a tab's width is not statically knowable");
                    var content = DefaultChrome(el, info, theme);
                    if (content.Blocked is not null) return content;
                    return new(content.Inset + items + DefaultSideStripMargin + frame, true, false, null);
                }
            }
        }

        // ⚠ ExpandDirection 左右：預設範本（Aero2）把標題放在旁邊的一欄，**不轉向**，內容拿剩下的寬度。
        //   LayoutOracle「Expander Right／Left content…」實測：那一欄 = max(標題寬, 箭頭 19) + 2 + 左右 Padding；
        //   內容區照上方的排法再扣一次 Padding（ToggleButton 與 ExpandSite 都綁 Padding）。標題寬含它自己的 Margin。
        //   專案自己的範本、外部佈景：標題那欄怎麼排沒量過 → 不知道。
        if (EndsWithAny(local, "Expander"))
        {
            var direction = _styles.ResolveEx(el, "ExpandDirection", inheritable: false);
            if (direction.IsUnreadable)
                return new(0, false, false, "ExpandDirection of <Expander> is not statically readable");
            if (direction.IsValue && IsOneOf(direction.Value, "Left", "Right"))
            {
                if (_styles.TemplateOf(el).Kind != TemplateKind.Default || theme is not null || !ChromeTable.IsWpf(el))
                    return new(0, false, false, "the header of <Expander> is placed beside the content, in a template XamlFit has not measured");
                if ((_measurer as ElementMeasurer)?.SideHeaderWidth(el, 0) is not { } header)
                    return new(0, false, false, "the header of <Expander> is placed beside the content, and its width is not statically knowable");
                var content = DefaultChrome(el, info, theme);
                if (content.Blocked is not null) return content;
                var padding = Thickness(el, "Padding");
                if (padding.Blocked is { } paddingWhy) return new(0, false, false, paddingWhy);
                return new(content.Inset + Math.Max(header, SideHeaderArrow) + 2 + padding.Sum, true, false, null);
            }
        }

        // 範本被換掉了？換成專案裡看得到的範本就從它算；看不到就是不知道
        var template = _styles.TemplateOf(el);
        switch (template.Kind)
        {
            case TemplateKind.Unknown:
                return new(0, false, false, $"chrome of <{DisplayName(el)}> is unknown: it {template.Why}");

            case TemplateKind.Theme:
                {
                    // 量過的佈景（prototype/ThemeChrome）：只用在量的那種控制項上
                    var t = template.Theme!;
                    if (!ChromeTable.IsWpf(el) || t.TargetType != local)
                        return new(0, false, false, $"chrome of <{DisplayName(el)}> is unknown: {template.Why} was measured on <{t.TargetType}>");
                    if (t.Chrome is not { } measured)
                        return new(0, false, false, $"chrome of <{DisplayName(el)}> is unknown: {template.Why} does not pass its content width through");
                    // ScrollViewer 量的是捲軸關掉時；捲軸在的時候再加佈景的捲軸寬（DefaultChrome 依 VerticalScrollBarVisibility 決定扣不扣）
                    if (local == "ScrollViewer")
                    {
                        if (ThemeScrollBarWidth(el) is not { } bar)
                            return new(0, false, false, $"chrome of <{DisplayName(el)}> is unknown: the theme's scroll bar width was not measured");
                        measured += bar;
                    }
                    var themed = DefaultChrome(el, new ChromeInfo(ChromeKind.Control, measured, "", t.PaddingMode, t.Padding, t.BorderMode, t.Border), theme);
                    return themed.Blocked is not null ? themed : new(themed.Inset + frame, true, themed.AssumedScrollBar, null);
                }

            case TemplateKind.Custom:
                {
                    var (custom, why, trailing) = AgreedTemplateChrome(el, template, header: false, () => DefaultChrome(el, info, theme));
                    // 換了範本的 ScrollViewer：範本算內距時把垂直捲軸當成在（Auto 時那是假設，要在結果裡講出來）
                    var assumedBar = EndsWithAny(local, "ScrollViewer") && VerticalBarIsAssumed(el);
                    return custom is { } c
                        ? new(c + frame, frame > 0, assumedBar, null) { Trailing = trailing }
                        : new(0, false, false,
                            $"chrome of <{DisplayName(el)}> is unknown: {template.Why} replaces the ControlTemplate, and {why}");
                }
        }

        var byTable = DefaultChrome(el, info, theme);
        return byTable.Blocked is not null
            ? byTable
            : new(byTable.Inset + frame, byTable.UsedChrome || frame > 0, byTable.AssumedScrollBar, null) { Trailing = byTable.Trailing };
    }

    /// <summary>
    /// 同一個樣式有好幾份定義時：每一份的範本都算一次內距，**全部一致才採用**。
    /// 候選裡的 null 代表「那一份沒換範本」，用預設範本的表值去比。
    /// </summary>
    private (double? Chrome, string Why, double Trailing) AgreedTemplateChrome(
        XElement control, TemplateInfo template, bool header, Func<InsetResult> byDefaultTemplate)
    {
        // 最外層的一次判斷（範本裡的控制項再判斷時已經在裡面）：範本計算的預算從這裡起算（見 TemplateBudget）
        if (_inTemplateSession) return AgreedTemplateChromeCore(control, template, header, byDefaultTemplate);
        _inTemplateSession = true;
        _templateEvaluations = 0;
        try { return AgreedTemplateChromeCore(control, template, header, byDefaultTemplate); }
        finally { _inTemplateSession = false; }
    }

    private (double? Chrome, string Why, double Trailing) AgreedTemplateChromeCore(
        XElement control, TemplateInfo template, bool header, Func<InsetResult> byDefaultTemplate)
    {
        var alternatives = template.Alternatives ?? [template.Template];
        double? agreed = null;
        var trailing = double.PositiveInfinity;   // 右側的內距：取每一份定義裡最小的（只會少原諒、不會多原諒）

        foreach (var alternative in alternatives)
        {
            double value;
            if (alternative is null)
            {
                var fallback = byDefaultTemplate();
                if (fallback.Blocked is { } blocked) return (null, $"one definition keeps the default template, whose {blocked}", 0);
                value = fallback.Inset;
                trailing = Math.Min(trailing, fallback.Trailing);
            }
            else
            {
                var (chrome, why, right) = TemplateChrome(control, alternative, header);
                if (chrome is not { } c) return (null, why, 0);
                value = c;
                trailing = Math.Min(trailing, right);
            }

            if (agreed is { } a && Math.Abs(a - value) > 0.01)
                return (null, string.Create(CultureInfo.InvariantCulture,
                    $"its {alternatives.Count} definitions give different chrome ({a:F1} and {value:F1} DIP)"), 0);
            agreed = value;
        }

        return (agreed, "", double.IsFinite(trailing) ? Math.Max(0, trailing) : 0);
    }

    /// <summary>預設範本的內距：查表，再依明寫的 Padding／BorderThickness 調整。</summary>
    private InsetResult DefaultChrome(XElement el, ChromeInfo info, string? theme)
    {
        var local = el.Name.LocalName;

        if (info.Kind == ChromeKind.Unknown)
            return new(0, false, false, $"chrome of <{DisplayName(el)}> is unknown: {info.Why}");

        // ── 預設範本：查表 ──
        // 表裡的數字已經含了預設的 Padding 與 BorderThickness。明寫了就換掉那一份，不是再加一份
        //（第一版是再加一份：<Label Padding="0"> 被算成還有 10 的內距）。
        // 只有實測過「一比一換算」的控制項才這樣做；其他的照舊加上去（偏保守）。
        double sum = info.Chrome;

        var padding = Thickness(el, "Padding");
        if (padding.Blocked is { } paddingWhy) return new(0, false, false, paddingWhy);
        var border = Thickness(el, "BorderThickness");
        if (border.Blocked is { } borderWhy) return new(0, false, false, borderWhy);

        if (padding.IsSet) sum += info.PaddingDelta(padding.Sum);
        if (border.IsSet) sum += info.BorderDelta(border.Sum);

        // ScrollViewer 的 chrome 就是垂直捲軸：Disabled／Hidden 時不佔空間
        if (ChromeTable.IsWpf(el, "ScrollViewer"))
        {
            var v = _styles.ResolveEx(el, "VerticalScrollBarVisibility", inheritable: false);
            if (v.IsUnreadable)
                return new(0, false, false, $"VerticalScrollBarVisibility of <{local}> is not statically readable");
            if (v.IsValue && IsOneOf(v.Value, "Disabled", "Hidden")) return new(sum - info.Chrome, false, false, null);
            return new(sum, true, true, null);
        }

        sum = Math.Max(0, sum);

        // 預設範本是「Border（BorderThickness）裡放 ContentPresenter（Margin=Padding）」的控制項：
        // 明寫的右邊 Padding／BorderThickness 在內容右邊。沒寫的不算（少原諒）
        var trailing = theme is null && ChromeTable.IsWpf(el) && local is "Button" or "ToggleButton" or "RepeatButton" or "Label"
            ? Math.Max(0, (padding.IsSet ? padding.Right : 0) + (border.IsSet ? border.Right : 0))
            : 0;
        return new(sum, sum > 0, false, null) { Trailing = Math.Min(trailing, sum) };
    }

    /// <summary>量過的佈景裡垂直捲軸的寬度；跟著系統的用工具的上限。不知道回 null。</summary>
    internal double? ThemeScrollBarWidth(XElement inScope)
    {
        if (inScope.Document?.Annotation<ExternalTheme>()?.Profile is not { } profile
            || !profile.Controls.TryGetValue("ScrollBar", out var bar) || bar.Chrome is not { } width) return null;
        return bar.FollowsSystem ? Math.Max(width, _chrome.ScrollBarWidth) : width;
    }

    /// <summary>給 <see cref="ElementMeasurer"/> 用：元素內部吃掉的寬度；不知道回 null。</summary>
    internal double? ContentInset(XElement el)
    {
        var inner = InnerInset(el, ThemeOf(el));
        return inner.Blocked is null ? inner.Inset : null;
    }

    /// <summary>標題區的內距（GroupBox／Expander 的 Header）。跟內容區的不一樣（LayoutOracle 實測 9 與 27）。</summary>
    private InsetResult HeaderInset(XElement el, string? theme)
    {
        var local = el.Name.LocalName;

        var template = _styles.TemplateOf(el);
        switch (template.Kind)
        {
            case TemplateKind.Unknown:
                return new(0, false, false, $"chrome of the header of <{DisplayName(el)}> is unknown: it {template.Why}");

            case TemplateKind.Custom:
                {
                    var (custom, why, _) = AgreedTemplateChrome(el, template, header: true, () => DefaultHeader(el, theme));
                    return custom is { } c
                        ? new(c, false, false, null)
                        : new(0, false, false,
                            $"chrome of the header of <{DisplayName(el)}> is unknown: {template.Why} replaces the ControlTemplate, and {why}");
                }
        }

        return DefaultHeader(el, theme);
    }

    private InsetResult DefaultHeader(XElement el, string? theme)
    {
        var local = el.Name.LocalName;

        var border = Thickness(el, "BorderThickness");
        if (border.Blocked is { } blocked) return new(0, false, false, blocked);

        if (_chrome.HeaderChrome(local, ChromeTable.IsWpf(el), theme) is not { } chrome)
            return new(0, false, false,
                $"chrome of the header of <{DisplayName(el)}> is unknown: " +
                (theme is not null && ChromeTable.IsWpf(el) ? $"the external theme {theme} restyles it" : "there is no chrome data for it"));

        return new(chrome + border.Sum, chrome > 0, false, null);
    }

    // ───────────────────────── 從專案自己的範本算內距 ─────────────────────────

    private const string WpfNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private readonly Dictionary<(XElement Template, string Signature), (double? Chrome, string Why, double Trailing)> _templateChrome = [];
    private int _templateDepth;

    /// <summary>
    /// 控制項換了範本時，內距表不適用 —— 但範本就在專案裡，內距可以從它算出來。
    ///
    /// 做法：把範本的內容複製出來、外面套一個已知寬度的框，然後用**同一個** <see cref="Resolve(XElement)"/>
    /// 去問「ContentPresenter 拿得到多寬」。框寬減掉它就是範本吃掉的寬度。
    /// 範本裡的 <c>{TemplateBinding Padding}</c> 換成控制項實際生效的值（沒設定就用佈景的預設值）。
    ///
    /// 用兩個不同的框寬各算一次：差額必須一樣，內距才是一個常數。不一樣（範本裡有比例分配）就放棄。
    ///
    /// ⚠ 實跑 QuillNest：130 個位置的 Button／ComboBox／RadioButton 用的是專案自己的深色範本。
    ///   第一版照樣套 Aero2 的數字（錯）；改成「不知道」之後可解析率從 96% 掉到 35%（對，但沒用）。
    ///   這個函式是第三條路：算出真的數字。
    /// </summary>
    private (double? Chrome, string Why, double Trailing) TemplateChrome(XElement control, XElement template, bool header)
    {
        if (_templateDepth >= 3) return (null, "that template nests other templated controls too deeply", 0);

        var roots = template.Elements().Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal)).ToList();
        if (roots.Count != 1) return (null, "that template does not have exactly one root element", 0);

        // TreeView（項目一層層縮排）、DataGrid（欄有自己的尺寸系統）：範本裡的排法不是一個「內距」說得完的
        var controlName = control.Name.LocalName;
        if (EndsWithAny(controlName, "TreeView", "DataGrid"))
            return (null, "the control lays out items, which a single chrome figure cannot describe", 0);

        // 0.7.0：ListBox／ListView／ItemsControl 的自訂範本。項目畫在範本的 ItemsPresenter 裡，
        // 所以內距 = 控制項外框到 ItemsPresenter 之間的東西（LayoutOracle「ListBox template…」實測）。
        // 捲軸與水平捲動：ListBox／ListView 範本裡的 ScrollViewer 跟著清單自己的 ScrollViewer.* 設定（WPF 把它綁到範本的父層），
        // 那部分照預設範本的規則算（Step 的 ScrollingLists）；這裡把複本的捲軸關掉、只量內距。
        // 範本的 ScrollViewer 自己寫死了捲軸、或用 IsItemsHost 的面板自己排項目 → 不知道。
        var isItemsList = !header && EndsWithAny(controlName, "ListBox", "ListView", "ItemsControl");

        // ScrollViewer 的內容宿主是 ScrollContentPresenter。換了捲軸樣式的 App 幾乎都會重寫它的範本
        //（實查 ScreenToGif：296 個位置卡在這裡）。垂直捲軸照舊假設它在。
        var isScrollViewer = controlName.EndsWith("ScrollViewer", StringComparison.Ordinal);

        List<List<int>> presenters;
        if (isItemsList)
        {
            if (roots[0].DescendantsAndSelf().Any(e => string.Equals(e.Attribute("IsItemsHost")?.Value.Trim(), "True", StringComparison.OrdinalIgnoreCase)))
                return (null, "that template lays the items out in its own panel (IsItemsHost)", 0);
            presenters = [];
            FindItemsPresenters(roots[0], [], presenters);
            if (presenters.Count != 1)
                return (null, presenters.Count == 0 ? "that template has no ItemsPresenter" : $"that template has {presenters.Count} ItemsPresenters", 0);
        }
        else
        {
            // 這個控制項的「內容」是哪個屬性：ComboBox 關起來時顯示的是選中的項目，TabControl 是選中的分頁
            var contentSource = header ? "Header"
                : controlName.EndsWith("ComboBox", StringComparison.Ordinal) ? "SelectionBoxItem"
                : controlName.EndsWith("TabControl", StringComparison.Ordinal) ? "SelectedContent"
                : "Content";

            var hosts = new List<(List<int> Path, string Source)>();
            FindHosts(roots[0], [], hosts, isScrollViewer ? "ScrollContentPresenter" : "ContentPresenter", controlName);

            // 範本裡常常不只一個內容宿主（標題、浮動提示、圖示…）。要的是顯示這個控制項「內容」的那一個
            presenters = hosts.Where(h => h.Source == contentSource).Select(h => h.Path).ToList();
            if (presenters.Count == 0 && !header && contentSource != "Content")
                presenters = hosts.Where(h => h.Source == "Content").Select(h => h.Path).ToList();

            if (presenters.Count != 1)
                return (null, presenters.Count == 0
                    ? $"that template has no element that hosts the {contentSource}"
                    : $"that template has {presenters.Count} elements that host the {contentSource}", 0);
        }

        var clone = new XElement(roots[0]);
        var presenter = clone;
        foreach (var index in presenters[0]) presenter = presenter.Elements().ElementAt(index);

        if (isItemsList)
        {
            var scrollingList = EndsWithAny(controlName, ScrollingLists);
            for (var e = presenter.Parent; e is not null; e = e.Parent)
            {
                if (!e.Name.LocalName.EndsWith("ScrollViewer", StringComparison.Ordinal)) continue;
                var h = e.Attribute("HorizontalScrollBarVisibility");
                var v = e.Attribute("VerticalScrollBarVisibility");
                bool Literal(XAttribute? a) => a is not null && TemplateBindingProperty(a.Value, controlName) is null;
                if (scrollingList)
                {
                    if (Literal(h) || Literal(v))
                        return (null, "the ScrollViewer in that template sets its own scroll bars", 0);
                    e.SetAttributeValue("HorizontalScrollBarVisibility", "Disabled");
                    e.SetAttributeValue("VerticalScrollBarVisibility", "Disabled");
                }
                else if (!Literal(h) || !Literal(v))
                    // ItemsControl 的預設樣式沒設 ScrollViewer.*：範本的 ScrollViewer 拿到什麼沒實測，不猜
                    return (null, "the ScrollViewer in that template takes its scroll bars from the ItemsControl", 0);
            }
        }

        // 標籤列在左右兩側：範本靠 TabStripPlacement 的觸發器重排（標籤列那一欄變 Auto…）。
        // 這個屬性是靜態讀得到的，所以把那些觸發器先套到複本上。
        // TabControl 的結果取決於它的標籤（每個語言的標題寬度都不同）→ 不快取。
        var placement = SidePlacement(control);
        var itemsDependent = false;
        if (placement is not null)
        {
            if (ApplyPlacementTriggers(template, clone, placement) is { } triggerWhy) return (null, triggerWhy, 0);
            itemsDependent = controlName.EndsWith("TabControl", StringComparison.Ordinal);
        }

        // 範本自己在內容上設了字型 → 我們量文字用的字型就不對了
        for (XElement? e = presenter; e is not null; e = e.Parent)
            foreach (var a in e.Attributes())
            {
                var property = PropertyName.Normalize(a.Name.LocalName);
                if (property is "FontSize" or "FontFamily" or "FontWeight" or "FontStretch"
                    && TemplateBindingProperty(a.Value, controlName) != property)
                    return (null, $"that template sets {property} on the content", 0);
            }

        // {TemplateBinding X} → 控制項實際生效的 X
        var signature = new System.Text.StringBuilder();
        var defaults = ThemeOf(control) is null ? _chrome.DefaultsOf(control.Name) : null;
        foreach (var e in clone.DescendantsAndSelf())
        {
            foreach (var a in e.Attributes().ToList())
            {
                if (TemplateBindingProperty(a.Value, controlName) is not { } property) continue;

                // ScrollViewer 算出來的捲軸可見性：垂直的照控制項的設定（沒關掉就假設它在）；
                // 水平的不佔寬度
                if (isScrollViewer && property is "ComputedVerticalScrollBarVisibility" or "ComputedHorizontalScrollBarVisibility")
                {
                    var hidden = property == "ComputedHorizontalScrollBarVisibility";
                    if (!hidden)
                    {
                        var bar = _styles.ResolveEx(control, "VerticalScrollBarVisibility", inheritable: false);
                        if (bar.IsUnreadable) continue;
                        hidden = bar.IsValue && IsOneOf(bar.Value, "Disabled", "Hidden");
                    }
                    a.Value = hidden ? "Collapsed" : "Visible";
                    signature.Append(property).Append('=').Append(a.Value).Append(';');
                    continue;
                }

                var r = _styles.ResolveEx(control, property, inheritable: false);
                if (r.IsUnreadable) continue;   // 留著：用到它的地方會變成讀不出來

                string? value = r.IsValue ? r.Value : property switch
                {
                    // 沒人設定：拿到的是佈景預設樣式的值。只知道左右合計，平分到兩邊（只影響水平）
                    "Padding" when defaults is { } d => HalfAndHalf(d.Padding),
                    "BorderThickness" when defaults is { } d => HalfAndHalf(d.Border),
                    // 專案自己定義的控制項型別（clr-namespace 而且沒有指到別的組件）：
                    // 它的預設樣式就在專案裡、我們已經讀過了，沒設定就是相依屬性的預設值 0
                    "Padding" or "BorderThickness" when IsProjectType(control) => "0",
                    "Padding" or "BorderThickness" => null,
                    // 附加屬性：預設值寫在它的程式碼裡，不是「沒有」
                    _ when property.Contains('.', StringComparison.Ordinal) => null,
                    // 其他屬性（Background、HorizontalContentAlignment、Width…）沒設定就是沒有
                    _ => "",
                };

                if (value is null) continue;                 // 預設值不知道：留著，變成讀不出來
                if (value.Length == 0) a.Remove(); else a.Value = value;
                signature.Append(property).Append('=').Append(value).Append(';');
            }
        }

        // 範本內容的資源從控制項的位置往上找（見 LexicalContinuation），所以結果也取決於控制項在哪個資源範圍裡：
        // 同一個範本在兩個不同的 <Grid.Resources> 底下可能拿到不同的捲軸樣式，不能共用快取。
        signature.Append("@").Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(control.Document ?? (object)control));
        foreach (var scope in control.AncestorsAndSelf().Where(a => a.Elements().Any(e => e.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal))))
            signature.Append('/').Append(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(scope));
        var key = (template, signature.Append(header ? "H" : "C").Append(placement).ToString());
        if (!itemsDependent && _templateChrome.TryGetValue(key, out var cached)) return cached;

        // ⚠ 資安稽核 F28（後半）：側邊標籤列的寬度取決於這個 TabControl 自己的標籤，所以不進 _templateChrome（鍵裡沒有控制項），
        //   以前每個經過它的位置都重算一次。連同控制項本身一起備忘就是精確的（一次 Rescan 裡標籤不變；範本深度也在鍵裡）。
        if (itemsDependent && Cacheable(control))
            return Memo(_sideTemplates, (template, key.Item2, control, _templateDepth), () => EvaluateTemplate(control, clone, presenter));

        var before = Tally();
        var settled = _settled;
        var refusals = _refusals;
        var result = EvaluateTemplate(control, clone, presenter);

        // 預算擋掉過東西的結果是那一次的情境，不存（見 TemplateBudget）
        if (!itemsDependent && _refusals == refusals)
        {
            _templateChrome[key] = result;
            // 控制項在真的文件裡（鍵是穩定的）：之後誰再算到這裡都會命中，這一次查的字串不會再查第二次（見「快取」一節）。
            // 控制項在複本裡時鍵含複本文件，換一個複本就不會命中 —— 那些查詢照樣算進外面的備忘。
            if (Cacheable(control))
            {
                var after = Tally();
                _settled = (settled.Lookups + after.Lookups - before.Lookups, settled.Misses + after.Misses - before.Misses);
            }
        }
        return result;
    }

    private readonly Dictionary<(XElement Template, string Signature, XElement Control, int TemplateDepth), Memoized<(double? Chrome, string Why, double Trailing)>> _sideTemplates = [];

    /// <summary>
    /// 一次最外層的範本內距判斷（<see cref="AgreedTemplateChrome"/>）最多實際算幾個範本 —— 這是**上限**，不是備忘。
    ///
    /// ⚠ 資安稽核 F28：同一個樣式可以有任意多份定義，每份都要算；範本裡的控制項又有它自己的好幾份……最多三層，
    ///   就是 A + A² + A³ 次範本計算（A=150 時三百多萬次），而且每個檔案、每個資源範圍都重來。複本裡的結果天生不能共用
    ///   （範本內容的資源從複本往上找，不同的外層範本給的環境不同），所以只能設上限。
    ///   語料 55 個專案實測：一次判斷最多算 6 個範本（handycontrol），一般是 1–3 個；一個樣式最多 9 份定義
    ///   （avalondock 的 9 套主題）。上限取 1024：就算 9 套主題、三層全部巢狀（9 + 81 + 729 = 819）也還在裡面。
    ///   超過就是「量不到」，原因寫明是上限；結果只在這種情形下改變，而且一律往保守的方向（內距不知道 → 擋路者）。
    ///   一次判斷的工作量因此有上限（最多 1024 次範本計算），不再是 A³。
    /// </summary>
    private const int TemplateBudget = 1024;

    private bool _inTemplateSession;
    private int _templateEvaluations;

    private (double? Chrome, string Why, double Trailing) EvaluateTemplate(XElement control, XElement clone, XElement presenter)
    {
        if (++_templateEvaluations > TemplateBudget)
        {
            _refusals++;
            return (null, $"evaluating it takes more than {TemplateBudget} nested template evaluations (a safety limit)", 0);
        }

        (double?, string, double) result;
        _templateDepth++;
        try
        {
            var frame = new XElement(XName.Get("Border", WpfNamespace), new XAttribute("Width", "10000"), clone);
            frame.AddAnnotation(new StyleIndex.LexicalContinuation(control));   // 範本內容的資源從控制項的位置往上找
            var doc = new XDocument(frame);
            doc.AddAnnotation(new TemplateClone());   // 框寬下面會改：複本裡的元素不進快取
            if (control.Document?.Annotation<SourceFile>() is { } file) doc.AddAnnotation(file);
            if (control.Document?.Annotation<ExternalTheme>() is { } theme) doc.AddAnnotation(theme);

            AvailableWidth first, second;
            if (StyledFontOnPath(control, presenter, frame) is { } fontWhy)
                first = second = AvailableWidth.NotKnown(WidthStatus.Unmeasurable, fontWhy);
            else
            {
                first = Resolve(presenter, 2);
                frame.SetAttributeValue("Width", "20000");
                second = Resolve(presenter, 2);
            }

            if (first.Status != WidthStatus.Known || second.Status != WidthStatus.Known)
            {
                var failed = first.Status != WidthStatus.Known ? first : second;
                result = (null, $"the content width inside that template could not be resolved ({failed.Reason})", 0);
            }
            else if (Math.Abs((10000 - first.Px) - (20000 - second.Px)) > 0.01)
                result = (null, "that template does not give the content a fixed share of the width", 0);
            else
                result = (Math.Max(0, 10000 - first.Px), "", TemplateTrailing(presenter, clone));
        }
        finally { _templateDepth--; }

        return result;
    }

    /// <summary>
    /// 範本裡內容（presenter）右邊確定有多少空間：presenter 與它每一層祖先的右邊 Margin，
    /// 加上 Border 的右邊 Padding／BorderThickness。替換過 TemplateBinding 的複本上算。
    /// 路上有多個子元素的面板（內容可能被置中、旁邊可能有更寬的兄弟）、或 Border／Grid／ContentPresenter 以外的元素：0。
    /// 讀不出來的 Margin（可能是負的）：0。讀不出來的 Padding／BorderThickness（不會是負的）：那一項算 0。
    /// </summary>
    private static double TemplateTrailing(XElement presenter, XElement root)
    {
        double total = 0;
        for (var e = presenter; e is not null; e = e.Parent)
        {
            var local = e.Name.LocalName;
            if (local is not ("Border" or "Grid" or "ContentPresenter" or "ScrollContentPresenter")) return 0;
            if (!ReferenceEquals(e, presenter) && LayoutChildren(e).Count > 1) return 0;
            if (e.Attribute("FlowDirection") is not null || e.Attribute("LayoutTransform") is not null) return 0;

            var (_, marginRight, marginOk) = ParseThickness(e.Attribute("Margin")?.Value);
            if (!marginOk) return 0;
            total += marginRight;

            if (local == "Border")
                foreach (var property in (ReadOnlySpan<string>)["Padding", "BorderThickness"])
                {
                    var (_, right, ok) = ParseThickness(e.Attribute(property)?.Value);
                    if (ok && right > 0) total += right;
                }

            if (ReferenceEquals(e, root)) break;
        }
        return Math.Max(0, total);
    }

    private static readonly string[] FontProperties = ["FontFamily", "FontSize", "FontWeight", "FontStyle", "FontStretch"];

    /// <summary>
    /// 範本在內容的路徑上用**樣式**設了字型（Playnite 的 TabItem：TextBlock Style="{DynamicResource BaseTextBlockStyle}"）。
    /// 文字是用控制項自己的字型量的，所以樣式設的值要跟控制項的一樣（同一個資源也算），不然就不知道。
    /// </summary>
    private string? StyledFontOnPath(XElement control, XElement presenter, XElement frame)
    {
        for (var e = presenter; e is not null && e != frame; e = e.Parent)
        {
            if (e.Attribute("Style") is null) continue;
            foreach (var property in FontProperties)
            {
                var inTemplate = _styles.ResolveEx(e, property, inheritable: false);
                if (inTemplate.IsUnreadable) return $"the {property} a style sets on the content in that template is not statically readable";
                if (!inTemplate.IsValue) continue;
                var own = _styles.ResolveEx(control, property, inheritable: true);
                if (!own.IsValue || !string.Equals(own.Value!.Trim(), inTemplate.Value!.Trim(), StringComparison.Ordinal))
                    return $"that template sets {property} on the content through a style";
            }
        }
        return null;
    }

    /// <summary>TabControl（或它的 TabItem）的標籤列在左右兩側時回 Left／Right；其他情形（含讀不出來）回 null。</summary>
    private string? SidePlacement(XElement control)
    {
        var name = control.Name.LocalName;
        var owner = name.EndsWith("TabControl", StringComparison.Ordinal) ? control
            : name.EndsWith("TabItem", StringComparison.Ordinal) && control.Parent is { } p
              && p.Name.LocalName.EndsWith("TabControl", StringComparison.Ordinal) ? p
            : null;
        if (owner is null) return null;
        var r = _styles.ResolveEx(owner, "TabStripPlacement", inheritable: false);
        return r.IsValue && IsOneOf(r.Value, "Left", "Right") ? r.Value!.Trim() : null;
    }

    /// <summary>
    /// 把範本裡 <c>&lt;Trigger Property="TabStripPlacement" Value="…"&gt;</c> 的 Setter 套到複本上。
    /// 只接受「設定範本裡某個具名元素的某個屬性」；其他寫法（多條件、設在控制項本身、換樣式）回原因。
    /// </summary>
    private static string? ApplyPlacementTriggers(XElement template, XElement clone, string placement)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var triggers = template.Elements()
            .Where(e => e.Name.LocalName.EndsWith(".Triggers", StringComparison.Ordinal))
            .SelectMany(e => e.Elements());

        foreach (var trigger in triggers)
        {
            var mentions = trigger.DescendantsAndSelf().Any(d =>
                d.Attributes().Any(a => a.Name.LocalName is "Property" or "Binding"
                                        && a.Value.Contains("TabStripPlacement", StringComparison.Ordinal)
                                        && d.Name.LocalName is not "Setter"));
            if (!mentions) continue;
            if (trigger.Name.LocalName != "Trigger")
                return "that template rearranges itself with a multi-condition or data trigger on TabStripPlacement";
            if (!string.Equals(trigger.Attribute("Value")?.Value.Trim(), placement, StringComparison.OrdinalIgnoreCase)) continue;

            foreach (var setter in trigger.Elements())
            {
                if (setter.Name.LocalName != "Setter")
                    return "a TabStripPlacement trigger in that template does more than set properties";
                var property = setter.Attribute("Property")?.Value.Trim();
                var target = setter.Attribute("TargetName")?.Value.Trim();
                var value = setter.Attribute("Value")?.Value;
                if (property is null || value is null)
                    return "a TabStripPlacement trigger in that template sets a value that is not written as an attribute";
                if (target is null)
                    return $"a TabStripPlacement trigger in that template sets {property} on the control itself";
                var element = clone.DescendantsAndSelf().FirstOrDefault(e =>
                    (string?)e.Attribute(x + "Name") == target || (string?)e.Attribute("Name") == target);
                if (element is null)
                    return $"a TabStripPlacement trigger in that template targets {target}, which is not in it";

                // 「Border.Padding」是元素自己的 Padding；「hc:IconElement.Width」是附加屬性，冒號不能進屬性名（XName 會丟例外）
                var name = PropertyName.Normalize(property, element.Name.LocalName);
                if (name.Contains(':', StringComparison.Ordinal) || !System.Xml.XmlReader.IsName(name))
                    return $"a TabStripPlacement trigger in that template sets {property} of {target}, which this tool cannot read";
                var attached = name.Contains('.', StringComparison.Ordinal);
                if (name is "Style" or "Template"
                    || element.Elements().Any(c => c.Name.LocalName == (attached ? name : element.Name.LocalName + "." + name)))
                    return $"a TabStripPlacement trigger in that template replaces {property} of {target}";
                if (attached && element.Attributes().FirstOrDefault(a => a.Name.LocalName == name) is { } written)
                    written.Value = value;
                else
                    element.SetAttributeValue(name, value);
            }
        }
        return null;
    }

    /// <summary>
    /// 給 <see cref="ElementMeasurer"/> 量 TabItem 用：標題區的內距（標題文字以外的寬度）。不知道回 null。
    /// 範本裡有寫死寬度的元素時不量：標籤可能比「標題 + 內距」寬，算小了就是把內容區算大。
    /// </summary>
    internal double? ItemHeaderInset(XElement item)
    {
        var template = _styles.TemplateOf(item);
        if (template.Kind == TemplateKind.Custom)
            foreach (var alternative in template.Alternatives ?? [template.Template])
                if (alternative is not null && FixesAWidth(alternative)) return null;

        // WPF 預設的 TabItem 範本（Aero2）放在側邊：標題 + 左右 Padding（預設 6,2,6,2）；
        // BorderThickness 不影響寬度（LayoutOracle「default tabs」實測）
        if (template.Kind == TemplateKind.Default && ThemeOf(item) is null && ChromeTable.IsWpf(item, "TabItem"))
        {
            var padding = Thickness(item, "Padding");
            if (padding.Blocked is not null) return null;
            return padding.IsSet ? padding.Sum : DefaultTabItemPadding;
        }

        // 量過的佈景：TabItem 是把標題當內容量的，那個 chrome 就是標題區的內距（明寫的 Padding 照量到的規則換算）
        if (template.Kind == TemplateKind.Theme && template.Theme is { } theme && ChromeTable.IsWpf(item, "TabItem") && theme.TargetType == "TabItem")
        {
            if (theme.Chrome is not { } measured) return null;
            var padding = Thickness(item, "Padding");
            if (padding.Blocked is not null) return null;
            var info = new ChromeInfo(ChromeKind.Control, measured, "", theme.PaddingMode, theme.Padding, theme.BorderMode, theme.Border);
            var border = Thickness(item, "BorderThickness");
            if (border.Blocked is not null) return null;
            var sum = measured + (padding.IsSet ? info.PaddingDelta(padding.Sum) : 0) + (border.IsSet ? info.BorderDelta(border.Sum) : 0);
            return Math.Max(0, sum);
        }

        var inset = HeaderInset(item, ThemeOf(item));
        return inset.Blocked is null ? inset.Inset : null;
    }

    /// <summary>垂直捲軸是不是「假設在」：Auto（內容比視埠高才出現）、或讀不出來。Visible 是事實，Disabled／Hidden 不佔寬度。</summary>
    private bool VerticalBarIsAssumed(XElement scrollViewer)
    {
        var v = _styles.ResolveEx(scrollViewer, "VerticalScrollBarVisibility", inheritable: false);
        return v.IsUnreadable || (v.IsValue && IsOneOf(v.Value, "Auto"));
    }

    /// <summary>WPF 預設 TabItem 的 Padding（6,2,6,2）左右合計。</summary>
    private const double DefaultTabItemPadding = 12;

    /// <summary>WPF 預設 TabControl 範本裡，側邊標籤列靠內容那一側以外的邊距（Left 時 2,2,0,2；Right 時 0,2,2,2）。</summary>
    private const double DefaultSideStripMargin = 2;

    private static bool FixesAWidth(XElement template) =>
        template.Descendants().Any(e =>
            (e.Attribute("Width") is { } w && e.Name.LocalName != "RowDefinition" && !IsOneOf(w.Value, "Auto", "NaN"))
            || e.Attribute("MinWidth") is not null
            || (e.Name.LocalName == "Setter" && (string?)e.Attribute("Property") is "Width" or "MinWidth"));

    private static bool IsProjectType(XElement el)
    {
        var ns = el.Name.NamespaceName;
        return ns.StartsWith("clr-namespace:", StringComparison.Ordinal)
               && !ns.Contains(";assembly=", StringComparison.Ordinal);
    }

    private static string HalfAndHalf(double total) =>
        string.Create(CultureInfo.InvariantCulture, $"{total / 2:R},0,{total / 2:R},0");

    /// <summary>
    /// 範本裡的內容宿主，以及每一個顯示的是控制項的哪個屬性。不進巢狀的範本、樣式、資源與快顯。
    ///
    /// 宿主不一定是 ContentPresenter：控制項庫常用自己的包裝
    /// （<c>&lt;materialDesign:Ripple Content="{TemplateBinding Content}"/&gt;</c>、<c>mah:ContentControlEx</c>）。
    /// 任何把控制項的屬性綁到自己 <c>Content</c> 上的元素都算 —— 它自己的內距由解析器照常去算。
    /// </summary>
    /// <summary>範本裡的 ItemsPresenter（路徑是 Elements() 的索引，跟 <see cref="FindHosts"/> 一樣）。</summary>
    private static void FindItemsPresenters(XElement e, List<int> path, List<List<int>> found)
    {
        var local = e.Name.LocalName;
        if (local.EndsWith("Popup", StringComparison.Ordinal)
            || local.EndsWith(".Resources", StringComparison.Ordinal) || local.EndsWith(".Triggers", StringComparison.Ordinal))
            return;
        if (local == "ItemsPresenter") { found.Add([.. path]); return; }

        var i = 0;
        foreach (var child in e.Elements())
        {
            path.Add(i++);
            FindItemsPresenters(child, path, found);
            path.RemoveAt(path.Count - 1);
        }
    }

    private static void FindHosts(
        XElement e, List<int> path, List<(List<int> Path, string Source)> found, string presenterName, string controlName)
    {
        var local = e.Name.LocalName;
        if (TemplateHosts.Contains(local) || local.EndsWith("Popup", StringComparison.Ordinal)
            || local.EndsWith(".Resources", StringComparison.Ordinal) || local.EndsWith(".Triggers", StringComparison.Ordinal))
            return;

        var bound = TemplateBindingProperty(e.Attribute("Content")?.Value ?? "", controlName);

        if (local == presenterName)
        {
            found.Add(([.. path], e.Attribute("ContentSource")?.Value.Trim() ?? bound ?? "Content"));
            return;
        }

        if (bound is not null && !local.Contains('.', StringComparison.Ordinal))
        {
            found.Add(([.. path], bound));
            return;
        }

        var i = 0;
        foreach (var child in e.Elements())
        {
            path.Add(i++);
            FindHosts(child, path, found, presenterName, controlName);
            path.RemoveAt(path.Count - 1);
        }
    }

    /// <summary>
    /// <c>{TemplateBinding X}</c> 或 <c>{Binding X, RelativeSource={RelativeSource TemplatedParent}}</c> 的 X。
    /// 附加屬性（<c>{TemplateBinding hc:IconElement.Width}</c>）連擁有者一起回（IconElement.Width），跟樣式的 Setter 同一套名字 ——
    /// 截成 Width 就會讀到控制項自己的寬度。
    /// </summary>
    private static string? TemplateBindingProperty(string raw, string controlName)
    {
        var t = raw.Trim();
        if (!t.StartsWith('{') || !t.EndsWith('}')) return null;
        var inner = t[1..^1].Trim();

        string? property = null;
        if (inner.StartsWith("TemplateBinding", StringComparison.Ordinal))
            property = inner["TemplateBinding".Length..].Trim();
        else if (inner.StartsWith("Binding", StringComparison.Ordinal)
                 && inner.Contains("TemplatedParent", StringComparison.Ordinal))
        {
            var rest = inner["Binding".Length..].Trim();
            var comma = rest.IndexOf(',');
            property = (comma >= 0 ? rest[..comma] : rest).Trim();
            if (property.StartsWith("RelativeSource", StringComparison.Ordinal)) return null;
        }

        if (property is null) return null;
        if (property.StartsWith("Path=", StringComparison.Ordinal)) property = property["Path=".Length..].Trim();
        if (property.StartsWith("Property=", StringComparison.Ordinal)) property = property["Property=".Length..].Trim();
        property = PropertyName.Normalize(property, controlName);
        return property.Length > 0 && property.All(c => char.IsLetterOrDigit(c) || c is '_' or '.') ? property : null;
    }

    /// <summary>
    /// 視窗邊框。<c>Window.Width</c> 是**外框**寬，工作區比較窄（LayoutOracle 實測，見 control-chrome.json）。
    /// 第一版完全沒扣，等於每一個以視窗寬度為上界的位置都高估了 16 DIP。
    /// </summary>
    private ThicknessResult WindowFrame(XElement window)
    {
        // WindowChrome：內容畫滿整個視窗。
        // ⚠ 常常是寫在**樣式**裡（實查 Playnite 的 StandardWindowStyle），不只看元素本身。
        //   Setter 的值是一個物件（<Setter.Value><WindowChrome …/>），讀出來是「讀不出來」——
        //   那仍然代表有設定，而 WindowChrome 一設就沒有標準邊框。
        if (window.Attributes().Any(a => a.Name.LocalName.EndsWith("WindowChrome.WindowChrome", StringComparison.Ordinal))
            || window.Elements().Any(e => e.Name.LocalName.EndsWith("WindowChrome.WindowChrome", StringComparison.Ordinal))
            || _styles.ResolveEx(window, "WindowChrome.WindowChrome", inheritable: false).Kind != ResolveKind.NotSet)
            return new(0, null);

        var style = _styles.ResolveEx(window, "WindowStyle", inheritable: false);
        var resize = _styles.ResolveEx(window, "ResizeMode", inheritable: false);
        var transparent = _styles.ResolveEx(window, "AllowsTransparency", inheritable: false);

        if (style.IsUnreadable || resize.IsUnreadable || transparent.IsUnreadable)
            return new(0, "the frame of <Window> is unknown: WindowStyle, ResizeMode or AllowsTransparency is not statically readable");

        if (transparent.IsValue && IsOneOf(transparent.Value, "True")) return new(0, null);

        if (style.IsValue && IsOneOf(style.Value, "None"))
        {
            // 無邊框但可調整大小的視窗仍然有調整大小用的框
            var resizable = !resize.IsValue || IsOneOf(resize.Value, "CanResize", "CanResizeWithGrip");
            return new(resizable ? _chrome.WindowFrame : 0, null);
        }

        return style.IsValue && IsOneOf(style.Value, "ThreeDBorderWindow")
            ? new(_chrome.WindowFrameThreeD, null)
            : new(_chrome.WindowFrame, null);
    }

    /// <summary>
    /// 這個元素是不是一個 WPF 視窗（會有作業系統畫的邊框）：WPF 的 <c>Window</c>，
    /// 或檔案的根元素是名字以 Window 結尾、帶 <c>x:Class</c> 的子類別。
    ///
    /// ⚠ 實查 ScreenToGif：每個視窗都是專案自訂的 <c>&lt;n:ExWindow x:Class=…&gt;</c>，繼承自 Window、
    ///   沒有用 WindowChrome。第一版只對 WPF 內建的 Window 扣邊框，於是每個以視窗寬為上界的位置都多算 16 DIP。
    /// </summary>
    private static bool IsWindow(XElement el) =>
        ChromeTable.IsWpf(el, "Window")
        || (el.Parent is null && el.Name.LocalName.EndsWith("Window", StringComparison.Ordinal)
            && el.Attribute(XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml")) is not null);

    /// <summary>給訊息用的名稱：第三方元素帶上命名空間前綴（ui:Card），使用者才找得到。</summary>
    private static string DisplayName(XElement el)
    {
        var prefix = el.GetPrefixOfNamespace(el.Name.Namespace);
        return string.IsNullOrEmpty(prefix) ? el.Name.LocalName : $"{prefix}:{el.Name.LocalName}";
    }

    private readonly record struct ThicknessResult(double Sum, string? Blocked, bool IsSet = false)
    {
        public double Right { get; init; }
    }

    /// <summary>
    /// 左右兩邊加起來。
    /// ⚠ 讀不出來時**不能當成 0**。第一版這樣做還註明「偏保守」—— 方向寫反了：
    ///   少扣內距 = 高估可用寬度 = 漏報溢出。
    /// </summary>
    private ThicknessResult Thickness(XElement el, string property)
    {
        var r = _styles.ResolveEx(el, property, inheritable: false);
        if (r.IsUnreadable)
            return new(0, $"{property} of <{el.Name.LocalName}> is not statically readable ({r.Why})");
        if (!r.IsValue) return new(0, null);

        var (l, rr, ok) = ParseThickness(r.Value);
        return ok
            ? new(l + rr, null, IsSet: true) { Right = rr }
            : new(0, $"{property}=\"{r.Value}\" on <{el.Name.LocalName}> is not a thickness this tool can read");
    }

    /// <summary>Thickness 的三種寫法：「全」「左右,上下」「左,上,右,下」。</summary>
    internal static (double Left, double Right, bool Ok) ParseThickness(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return (0, 0, true);

        var parts = v.Trim().Split([',', ' '], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var n = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]) || !double.IsFinite(n[i]))
                return (0, 0, false);

        return parts.Length switch
        {
            1 => (n[0], n[0], true),
            2 => (n[0], n[0], true),
            4 => (n[0], n[2], true),
            _ => (0, 0, false),
        };
    }

    // ───────────────────────── Grid ─────────────────────────

    private (GridSolveResult Result, AvailableWidth? Own) TrySolveGrid(XElement grid, XElement child, int depth)
    {
        if (_measurer is null) return (new GridSolveResult(null, "Auto/* Grid column (no measurer available)"), null);

        var own = Resolve(grid, depth + 1);
        if (own.Status != WidthStatus.Known)
            return (new GridSolveResult(null,
                own.Status == WidthStatus.NoDeclaredLimit
                    ? "Auto/* Grid column whose own width is NoDeclaredLimit"
                    // 把根因帶出來：「Grid 自己的寬度算不出來」對使用者沒有用，他要知道是哪個東西擋住的
                    : own.Reason), null);

        var result = new GridSolver(new CachedMeasurer(this), _styles, this).Solve(grid, child, own.Px, depth);
        return result.Width is null
            ? (new GridSolveResult(null, $"Auto/* Grid column: {result.Reason}"), null)
            : (result, own);
    }

    private static bool IsGrid(string name) =>
        name.EndsWith("Grid", StringComparison.Ordinal)
        && !name.EndsWith("DataGrid", StringComparison.Ordinal)
        && !name.EndsWith("UniformGrid", StringComparison.Ordinal)
        && !name.EndsWith("PropertyGrid", StringComparison.Ordinal);

    private enum GridState { Fixed, Flexible, NoColumns }

    /// <summary>
    /// 子元素所在的欄是不是純固定像素。
    ///
    /// ⚠ 任何說不準的情形都回 Flexible（交給求解器，解不開就是 NeedsGrid）——
    ///   **不要回「不知道所以略過」**，略過等於當這個 Grid 不存在、直接用外層更寬的上界。
    ///   只有「完全沒有欄定義」才真的可以略過（那是單一欄，寬度就是 Grid 自己的寬）。
    /// </summary>
    /// <summary>
    /// WinUI／UWP 的 StackPanel.Spacing、Grid.ColumnSpacing 也可以由樣式設（autodarkmode 的 CustomStyles.xaml 就有）。
    /// 元素自己寫的改寫時已經換成邊距／固定欄（<see cref="WinUiRewrite"/> 留了記號），樣式設的沒換 —— 當成 0 是多給字空間，所以量不到。
    /// 沒有記號 → 不是 WinUI 的面板（WPF 沒有這兩個屬性；Avalonia 的樣式另一套），不管。
    /// </summary>
    internal string? StyledSpacing(XElement panel, string property)
    {
        var mark = (string?)panel.Attribute(XName.Get(property, WinUiRewrite.ConsumedNamespace));
        if (mark is null or WinUiRewrite.Applied) return null;
        if (mark == WinUiRewrite.Dropped)
            return $"<{panel.Name.LocalName}>'s {property} was written for a vertical panel, but a style makes it horizontal";
        var styled = _styles.ResolveEx(panel, property, inheritable: false);
        if (styled.Kind == ResolveKind.NotSet) return null;
        if (styled.IsValue && double.TryParse(styled.Value?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v == 0) return null;
        return $"WinUI: <{panel.Name.LocalName}>'s {property} comes from a style, which is not modelled";
    }

    private (GridState State, string Why, double Width) GridColumn(XElement grid, XElement child)
    {
        var defs = ColumnWidths(grid);
        if (defs.Count == 0) return (GridState.NoColumns, "no ColumnDefinitions", 0);

        var col = 0;
        if (child.Attribute("Grid.Column")?.Value is { } colAttr
            && !int.TryParse(colAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out col))
            return (GridState.Flexible, "non-numeric Grid.Column", 0);

        var span = 1;
        if (child.Attribute("Grid.ColumnSpan")?.Value is { } sp
            && !int.TryParse(sp, NumberStyles.Integer, CultureInfo.InvariantCulture, out span))
            return (GridState.Flexible, "non-numeric Grid.ColumnSpan", 0);

        // WPF 會把超出範圍的欄號夾到最後一欄
        col = Math.Clamp(col, 0, defs.Count - 1);
        span = Math.Max(1, span);

        double total = 0;
        for (var i = col; i < col + span && i < defs.Count; i++)
        {
            if (defs[i] is not { } w) return (GridState.Flexible, $"column {i} is not a plain fixed width", 0);
            total += w;
        }

        return total > 0 ? (GridState.Fixed, $"column {col}", total) : (GridState.Flexible, "zero-width column", 0);
    }

    /// <summary>每一欄的固定寬度；Auto／星號／帶 Min/Max 限制的是 null（交給求解器）。一個 Grid 讀一次（只讀屬性與資源）。</summary>
    private List<double?> ColumnWidths(XElement grid)
    {
        if (!Cacheable(grid)) return ReadColumnWidths(grid);
        if (!_columnWidths.TryGetValue(grid, out var widths)) _columnWidths[grid] = widths = ReadColumnWidths(grid);
        return widths;
    }

    private readonly Dictionary<XElement, List<double?>> _columnWidths = [];

    private List<double?> ReadColumnWidths(XElement grid)
    {
        var result = new List<double?>();

        if (grid.Attribute("ColumnDefinitions")?.Value is { Length: > 0 } shorthand)
        {
            foreach (var part in shorthand.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                result.Add(TryLength(part, out var w) ? w : null);
            return result;
        }

        var holder = grid.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".ColumnDefinitions", StringComparison.Ordinal));
        if (holder is null) return result;

        foreach (var cd in holder.Elements().Where(e => e.Name.LocalName == "ColumnDefinition"))
        {
            var w = _styles.AttributeValue(cd, "Width");
            var constrained = cd.Attribute("MinWidth") is not null || cd.Attribute("MaxWidth") is not null
                              || cd.Attribute("SharedSizeGroup") is not null || cd.Attribute("Style") is not null;
            // ⚠ Width 省略時預設是 "*"（彈性），不是 Auto，也不是 0
            result.Add(!constrained && w.IsValue && TryLength(w.Value, out var px) ? px : null);
        }

        return result;
    }

    /// <summary>
    /// UniformGrid 的欄數（LayoutOracle 實測）：有 <c>Columns</c> 就用它；只有 <c>Rows</c> 時是
    /// ⌈子元素數 ÷ Rows⌉；都沒有時是 ⌈√子元素數⌉。算不出來回 null。
    /// </summary>
    private int? UniformColumns(XElement grid)
    {
        if (grid.Attribute("FirstColumn") is not null) return null;

        var columns = _styles.ResolveEx(grid, "Columns", inheritable: false);
        if (columns.IsUnreadable) return null;
        if (columns.IsValue)
            return int.TryParse(columns.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c) && c > 0 ? c : null;

        var children = LayoutChildren(grid);
        // 折疊的子元素不佔格子，而 Visibility 常常是綁定的
        if (children.Count == 0 || children.Any(c => c.Attribute("Visibility") is not null)) return null;

        var rows = _styles.ResolveEx(grid, "Rows", inheritable: false);
        if (rows.IsUnreadable) return null;
        if (rows.IsValue)
            return int.TryParse(rows.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) && r > 0
                ? (int)Math.Ceiling(children.Count / (double)r)
                : null;

        return (int)Math.Ceiling(Math.Sqrt(children.Count));
    }

    // ───────────────────────── 小工具 ─────────────────────────

    internal static bool TryLength(string? v, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(v)) return false;
        v = v.Trim();
        if (v.Equals("Auto", StringComparison.OrdinalIgnoreCase)) return false;
        if (v.Equals("NaN", StringComparison.OrdinalIgnoreCase)) return false;   // Width="NaN" 就是 Auto
        if (v.EndsWith('*')) return false;
        if (v.StartsWith('{')) return false;
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               && double.IsFinite(value) && value > 0;
    }

    internal static bool IsOneOf(string? v, params string[] options)
    {
        if (v is null) return false;
        foreach (var o in options)
            if (v.Trim().Equals(o, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>後綴比對：MahApps 的 MetroTabItem 要對得上 TabItem。
    /// ⚠ 只用來判斷**行為類別**（它是分頁標籤、是清單）。內距的數字不能這樣套 —— 見 ChromeTable。</summary>
    internal static bool EndsWithAny(string name, params string[] suffixes)
    {
        foreach (var s in suffixes)
            if (name.EndsWith(s, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>⚠ IXmlLineInfo.HasLineInfo 是方法不是屬性，不能用屬性模式比對。</summary>
    internal static int LineOf(XObject o) =>
        o is IXmlLineInfo li && li.HasLineInfo() ? li.LineNumber : 0;
}
