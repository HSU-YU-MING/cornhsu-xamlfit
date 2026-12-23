using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace XamlFit.Core.Xaml;

/// <summary>
/// 一個 Avalonia 專案裡、會讓內建內距表與預設字型不再成立的東西：主題、樣式、ControlTheme、主題資源。
///
/// 內距表（<c>avalonia-fluent-chrome.json</c>）量的是**原封不動的 FluentTheme**。Avalonia 的樣式是 CSS 那一類
/// 的選擇器，可以從任何檔案改掉任何一種控制項的 Padding 或字級；專案也可以定義 Fluent 範本讀的資源鍵
/// （<c>ButtonPadding</c>、<c>ControlContentThemeFontSize</c>），或整個換一套主題。那些都在別處 ——
/// 只看文字所在的檔案會照原本的表量，而那正好錯在「看起來裝得下」那一邊。
///
/// 所以這一版刻意保守：
/// <list type="bullet">
/// <item>App.axaml 的主題不是單純的 FluentTheme、樣式或資源從掃描範圍外引進、定義了 Fluent 的主題資源鍵
///   → 那個 App 的資料夾底下的 Avalonia 文字全部量不到（<see cref="ScopeReason"/>）。
///   ⚠ 範圍是「App.axaml 所在的資料夾」，不是整個掃描範圍：一個 repo 常有好幾個 App（範例、測試），
///   其中一個換了主題不能把其他的一起擋掉（語料實跑：avalonia 的 ControlCatalog 不套 FluentTheme，
///   第一版因此把 1,030 個別的 App 的 TextBlock 擋掉）。不在任何 App 底下的檔（控制項函式庫）不知道
///   被誰用 → 量不到。在那種檔裡定義的樣式與資源鍵 → 每個 App 都算。</item>
/// <item>樣式（<c>&lt;Style Selector&gt;</c>）設了不在 <see cref="Harmless"/> 裡的屬性 → 選擇器指到的元素量不到；
///   設的是會繼承的字型屬性時，連它底下的元素一起。只看選擇器的最後一段（後代組合子當成不存在 ——
///   多擋不少擋），<c>/template/</c> 擋的是範本的擁有者。</item>
/// <item>沒有 x:Key 以外的條件的 ControlTheme（<c>x:Key="{x:Type Button}"</c>）→ 那一種控制項量不到。</item>
/// </list>
/// 擋下來的元素由 <see cref="AvaloniaRewrite"/> 搬進「沒建模」的命名空間，原因照樣進報告。
/// </summary>
public sealed partial class AvaloniaProject
{
    private const string AvaloniaNs = AvaloniaRewrite.AvaloniaNamespace;
    private const string XamlNs = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>App.axaml 所在的資料夾（"" = 掃描根）→ 那個 App 底下全部量不到的原因（null = 沒有）。</summary>
    private readonly Dictionary<string, string?> _apps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>不在任何 App 底下的檔案裡的資源鍵、外部引用：每個 App 都受影響。</summary>
    private string? _everywhere;

    private readonly List<Rule> _rules = [];

    /// <summary>依型別分桶（沒有型別的在 "*"），值是規則在 <see cref="_rules"/> 的位置 —— 比對時取最前面的那條，訊息跟逐條比的時候一樣。</summary>
    private readonly Dictionary<string, List<int>> _byType = new(StringComparer.Ordinal);

    /// <summary>
    /// 一個選擇器最長幾個字、整個專案最多幾條樣式規則。⚠ 這兩個上限擋的是**別人的 repo 放大成我們的工作量**：
    /// 每一個元素都要跟每一條規則比一次，而一個逗號就是一條規則，所以一份 1 MB 的檔可以塞出幾十萬條，
    /// 巢狀的 <c>^</c> 樣式還會把外層的長選擇器各抄一份進原因句。超過就把那個範圍整個擋下來（量不到，不是沒事）。
    /// 語料實查（2026-12-22，`~/.xamla11y-corpus` 的 .axaml）：最長的選擇器 510 字（sukiui 的 ScrollBarBehaviorStyles），一個專案所有選擇器的選項合計最多 2,201 個（fluentavalonia）。
    /// </summary>
    internal const int MaxSelectorLength = 2000;
    internal const int MaxRules = 5000;

    /// <param name="Scope">定義它的檔案屬於哪個 App（資料夾）；null = 不在任何 App 底下，每個 App 都算。</param>
    private sealed record Rule(string? Type, string[] Classes, string? Name, bool Inherits, string Reason, string? Scope);

    /// <summary>這個檔案裡的 Avalonia 元素全部量不到的原因；null = 沒有這種原因（還要一個一個看樣式）。</summary>
    public string? ScopeReason(string rel)
    {
        if (AppOf(rel) is not { } app)
            return $"no Avalonia Application file (App.axaml) is in or above the folder of {rel}, so the theme it is shown with is unknown";
        return _apps[app] ?? _everywhere;
    }

    /// <summary>最近的、在這個檔案之上（或同一層）的 App 資料夾。</summary>
    private string? AppOf(string rel)
    {
        var dir = Dir(rel);
        string? best = null;
        foreach (var app in _apps.Keys)
            if ((app.Length == 0 || dir.StartsWith(app, StringComparison.OrdinalIgnoreCase)) && (best is null || app.Length > best.Length))
                best = app;
        return best;
    }

    /// <summary>"a/b/C.axaml" → "a/b/"；根目錄的檔 → ""。</summary>
    private static string Dir(string rel)
    {
        var r = rel.Replace('\\', '/');
        var slash = r.LastIndexOf('/');
        return slash < 0 ? "" : r[..(slash + 1)];
    }

    /// <summary>
    /// 樣式設了也不會改變寬度的屬性。⚠ 這是白名單：沒列在這裡的一律當成會改變寬度 ——
    /// 認不得的屬性當成沒影響，就是把不知道當成預設值。
    /// </summary>
    internal static readonly HashSet<string> Harmless = new(StringComparer.Ordinal)
    {
        "Background", "Foreground", "BorderBrush", "Opacity", "OpacityMask", "Cursor", "CornerRadius",
        "RenderTransform", "RenderTransformOrigin", "Transitions", "ZIndex", "Height", "MinHeight", "MaxHeight",
        "VerticalAlignment", "VerticalContentAlignment", "BoxShadow", "Fill", "Stroke", "StrokeThickness",
        "Effect", "Focusable", "IsHitTestVisible", "IsEnabled", "IsTabStop", "TabIndex", "ToolTip.Tip",
        "ToolTip.Placement", "ToolTip.ShowDelay", "Command", "CommandParameter", "TextDecorations", "CaretBrush",
        "SelectionBrush", "SelectionForegroundBrush", "Watermark", "PlaceholderText", "Background.Opacity",
        "FocusAdorner", "ClipToBounds", "Clip", "BackgroundSizing", "RowSpacing", "Grid.Row", "Grid.RowSpan",
        "Tag", "DataContext",
    };

    /// <summary>會往下繼承的、而且影響字寬的屬性：樣式設在容器上，裡面的字一起變。</summary>
    private static readonly HashSet<string> Inherited = new(StringComparer.Ordinal)
    {
        "FontFamily", "FontSize", "FontWeight", "FontStyle", "FontStretch", "FontFeatures", "LetterSpacing",
        "TextElement.FontFamily", "TextElement.FontSize", "TextElement.FontWeight", "TextElement.FontStyle",
        "TextElement.FontStretch", "TextBlock.FontFamily", "TextBlock.FontSize", "TextBlock.FontWeight",
        "TextBlock.FontStyle", "TextBlock.FontStretch", "TextBlock.LetterSpacing",
    };

    /// <summary>量過的三套主題（<see cref="ThemeOf"/> 回的就是這三個名字之一）。</summary>
    public const string FluentTheme = "FluentTheme";
    public const string SimpleTheme = "SimpleTheme";
    public const string SemiTheme = "SemiTheme";

    /// <summary>Semi.Avalonia 與 Ursa 的命名空間（<c>xmlns:semi="https://irihi.tech/semi"</c>）。</summary>
    internal const string SemiNamespace = "https://irihi.tech/semi";
    internal const string UrsaNamespace = "https://irihi.tech/ursa";

    /// <summary>
    /// 跟 SemiTheme 擺在一起也不改內距表的 Semi 家族附屬主題。<c>AVALONIA_ORACLE_THEME=semi+ursa</c>、<c>semi+aedit+dialoghost</c>
    /// 疊上去重量，表跟只有 SemiTheme 逐格相同（只多了它們自己的資源鍵）；另外三個只給 Popup 的轉場、ColorPicker、DataGrid
    /// （這兩種本來就沒建模）。⚠ Ursa 量起來一樣，是因為探針裡沒有 Ursa 的容器：它會改自己 ToolBar／ButtonGroup 裡的
    /// 一般控制項（<see cref="UrsaRestyled"/>），那幾種另外擋著。XamlA11y 的 <c>AvaloniaNames.SemiCompanions</c> 同一份。
    /// </summary>
    private static readonly HashSet<string> SemiCompanions = new(StringComparer.Ordinal)
    {
        "SemiPopupAnimations", "ColorPickerSemiTheme", "DataGridSemiTheme", "UrsaSemiTheme", "AvaloniaEditSemiTheme",
    };

    /// <summary>UrsaSemiTheme 的樣式會改的一般控制項（只在 Ursa 的 ToolBar、ButtonGroup 裡；XamlA11y 用 <c>--styles</c> 傾印讀到的）。</summary>
    private static readonly HashSet<string> UrsaRestyled = new(StringComparer.Ordinal) { "Button", "CheckBox", "ComboBox", "ToggleButton" };

    private static readonly HashSet<string> UrsaContainers = new(StringComparer.Ordinal) { "ToolBar", "ButtonGroup" };

    /// <summary>App 資料夾 → 它套的那一套量過的主題（null = 沒有、不只一套、或認不得）。</summary>
    private readonly Dictionary<string, string?> _themes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>App.axaml 套了 UrsaSemiTheme 的 App 資料夾。</summary>
    private readonly HashSet<string> _ursaApps = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 這個檔的 App 套的是哪一套量過的主題；沒有 App、沒套、套了兩套、或套的不是那三套 → null。
    /// 掃描器靠它決定哪一趟負責哪個檔（每一套主題一趟，各自的內距表與預設字級）。
    /// </summary>
    public string? ThemeOf(string rel) => AppOf(rel) is { } app ? _themes.GetValueOrDefault(app) : null;

    /// <param name="docs">專案裡全部的 Avalonia 檔（改寫前的原樣）與相對路徑。</param>
    /// <param name="themeResourceKeys">這一趟的主題的範本會讀的資源鍵（內距表的 themeResourceKeys）。</param>
    /// <param name="theme">這一趟量的是哪一套主題（<see cref="FluentTheme"/>、<see cref="SimpleTheme"/>、<see cref="SemiTheme"/>）。</param>
    /// <param name="themeFontReason">這套主題在這次宣告的字型下量不到的原因（SemiTheme 只在 Inter 下量）；null = 量得到。</param>
    public static AvaloniaProject Collect(IReadOnlyList<(XDocument Doc, string Rel)> docs, IReadOnlySet<string> themeResourceKeys,
        string theme = FluentTheme, string? themeFontReason = null)
    {
        var project = new AvaloniaProject();
        var rels = docs.Select(d => d.Rel.Replace('\\', '/')).ToList();
        XNamespace ava = AvaloniaNs;
        XNamespace x = XamlNs;
        XNamespace semi = SemiNamespace;

        var apps = docs.Where(d => d.Doc.Root?.Name == ava + "Application").ToList();
        foreach (var (_, rel) in apps) project._apps[Dir(rel)] = null;

        foreach (var (doc, rel) in apps)
        {
            var styles = doc.Root!.Element(ava + "Application.Styles");
            var found = new List<string>();
            var companions = new List<string>();
            var named = false;   // 套了查過、確定量不了的主題：原因已經講了，不再加「三套都沒套」那一句
            string? density = null;
            foreach (var s in styles?.Elements() ?? [])
            {
                if (s.Name == ava + FluentTheme)
                {
                    found.Add(FluentTheme);
                    if ((string?)s.Attribute("DensityStyle") is { } d && !d.Trim().Equals("Normal", StringComparison.Ordinal)) density = d;
                }
                else if (s.Name == ava + SimpleTheme) found.Add(SimpleTheme);
                else if (s.Name == semi + SemiTheme) found.Add(SemiTheme);
                else if (s.Name.Namespace == semi && SemiCompanions.Contains(s.Name.LocalName)) companions.Add(s.Name.LocalName);
                else if (DialogHostStyles(s.Name)) { }
                else if (s.Name == ava + "StyleInclude" && SemiInclude((string?)s.Attribute("Source"))) companions.Add(((string)s.Attribute("Source")!).Trim());
                else if (s.Name == ava + "StyleInclude")
                {
                    if (!Inside((string?)s.Attribute("Source"), rels))
                        project.Global(rel, $"{rel} includes styles from '{(string?)s.Attribute("Source")}', which is not among the scanned files");
                }
                else if (UnmeasurableTheme(s.Name) is { } why)
                {
                    named = true;
                    project.Global(rel, $"{rel} applies {s.Name.LocalName}: {why}", decisive: true);
                }
                else if (s.Name != ava + "Style" && s.Name != ava + "Styles")
                {
                    project.Global(rel, $"{rel} applies '{s.Name.LocalName}' in Application.Styles; {KnownThemes}");
                }
            }

            var recognised = found.Count == 1 ? found[0] : null;
            project._themes[Dir(rel)] = recognised;
            if (companions.Contains("UrsaSemiTheme")) project._ursaApps.Add(Dir(rel));

            if (styles is null)
                project.Global(rel, $"{rel} declares no Application.Styles, so the theme is unknown");
            else if (found.Count == 0 && !named)
                project.Global(rel, $"{rel} applies none of FluentTheme, SimpleTheme or SemiTheme; {KnownThemes}");
            else if (found.Count > 1)
                project.Global(rel, $"{rel} applies {string.Join(" and ", found)} together; each chrome table was measured with one theme");
            if (companions.Count > 0 && recognised != SemiTheme)
                project.Global(rel, $"{rel} applies '{companions[0]}', which was measured only together with SemiTheme");
            if (recognised is { } other && other != theme)
                project.Global(rel, $"{rel} applies {other}; this pass has the chrome of {theme} only");
            if (recognised == FluentTheme && density is not null)
                project.Global(rel, $"{rel} sets FluentTheme DensityStyle=\"{density}\"; the chrome table was measured with the normal density");
            if (recognised == theme && themeFontReason is not null)
                project.Global(rel, $"{rel} applies {theme}: {themeFontReason}");
        }

        foreach (var (doc, rel) in docs)
        {
            if (doc.Root is null) continue;
            foreach (var el in doc.Root.DescendantsAndSelf())
            {
                // 主題資源：專案自己定義了 Fluent 範本讀的鍵
                if ((string?)el.Attribute(x + "Key") is { } key && themeResourceKeys.Contains(key.Trim()))
                    project.Global(rel, $"{rel} defines '{key.Trim()}', a {theme} resource the chrome table was measured with");

                if (el.Name == ava + "ResourceInclude" || el.Name == ava + "MergeResourceInclude")
                    if (!Inside((string?)el.Attribute("Source"), rels))
                        project.Global(rel, $"{rel} merges resources from '{(string?)el.Attribute("Source")}', which is not among the scanned files");

                if (el.Name == ava + "ControlTheme" && (string?)el.Attribute(x + "Key") is { } themeKey
                    && TypeOfMarkup(themeKey) is { } themed)
                    project.AddRule(rel, new Rule(themed, [], null, true, $"a ControlTheme in {rel} replaces the {theme} look of {themed}", project.AppOf(rel)));

                if (el.Name == ava + "Style" && el.Attribute("Selector") is not null)
                    project.AddStyle(el, rel, project.AppOf(rel));
            }
        }
        return project;
    }

    private const string KnownThemes = "XamlFit knows the chrome of FluentTheme, SimpleTheme and SemiTheme";

    /// <summary>
    /// 拿 AvaloniaOracle 量過、確定靜態量不了的主題：說出真正的原因，不要只說「認不得」（那句話讓人以為等一版就會支援）。
    /// <list type="bullet">
    /// <item>FluentAvaloniaTheme（FluentAvaloniaUI 3.1.0）：App 啟動時問 Windows 的系統字型（DLL 裡有 IUISettings 與
    ///   「Segoe UI Variable」「Segoe UI」兩個字串；這台 Windows 11 上 --fonts 量到每種控制項都是 Segoe UI Variable）——
    ///   字型跟著 App 跑在哪一版 Windows 走，XAML 看不出來。內距也不是 FluentTheme 的：21 種量過的控制項有 11 種不同
    ///   （Button 18 → 24、CheckBox 28 → 36），所以也不能借 Fluent 的表。</item>
    /// <item>SukiTheme（SukiUI 7.0.1，疊在 FluentTheme 上）：字用它自己內嵌的 Quicksand，按鈕家族 15 號 SemiBold，
    ///   CheckBox 與 Label 卻留在 App 的字型（--fonts 量的）。表一種控制項只放得下一組字型，產生器直接拒絕產表。</item>
    /// </list>
    /// </summary>
    internal static string? UnmeasurableTheme(XName name) => name.LocalName switch
    {
        "FluentAvaloniaTheme" when name.NamespaceName is "using:FluentAvalonia.Styling"
            || name.NamespaceName.StartsWith("clr-namespace:FluentAvalonia.Styling", StringComparison.Ordinal) =>
            "it asks Windows for the system font when the app starts (Segoe UI Variable on Windows 11, Segoe UI on Windows 10, "
            + "another font elsewhere), so the font is not in the XAML; its control chrome also differs from FluentTheme's "
            + "(11 of 21 controls), so the text cannot be measured without running the app",
        "SukiTheme" when name.NamespaceName == "https://github.com/kikipoulet/SukiUI" =>
            "it draws text in its bundled Quicksand font (buttons at 15 pt SemiBold) but leaves CheckBox and Label in the app's font, "
            + "and restyles the controls FluentTheme drew; XamlFit has no chrome table for it",
        _ => null,
    };

    /// <summary>DialogHost.Avalonia 的 <c>DialogHostStyles</c>：只給 DialogHost 自己的 ControlTheme，疊在三套主題上重量，表都不變。</summary>
    private static bool DialogHostStyles(XName name) =>
        name.LocalName == "DialogHostStyles"
        && (name.NamespaceName.StartsWith("clr-namespace:DialogHostAvalonia", StringComparison.Ordinal)
            || name.NamespaceName.StartsWith("using:DialogHostAvalonia", StringComparison.Ordinal));

    /// <summary>Semi 給 DataGrid、ColorPicker 的那兩份 Index.axaml（只給那兩種的 ControlTheme，本來就沒建模）。</summary>
    private static bool SemiInclude(string? source) =>
        source?.Trim() is { } s
        && (s.Equals("avares://Semi.Avalonia.DataGrid/Index.axaml", StringComparison.OrdinalIgnoreCase)
            || s.Equals("avares://Semi.Avalonia.ColorPicker/Index.axaml", StringComparison.OrdinalIgnoreCase));

    /// <summary>記一個「整個範圍量不到」的原因：檔案在某個 App 底下就記給那個 App，否則每個 App 都算。</summary>
    /// <remarks>
    /// 一般是第一個記下的原因說了算（照 Application.Styles 的順序）。<paramref name="decisive"/> 的原因蓋過它：
    /// 套了查過、確定量不了的主題（FluentAvalonia、SukiUI）時，其他原因都修好也量不了 —— 報第一個擋路者
    /// （例如寫在前面的 AvaloniaEdit 樣式）會讓人以為修掉它就量得到（SukiUI 的示範 App 就是這樣）。
    /// </remarks>
    private void Global(string rel, string reason, bool decisive = false)
    {
        if (AppOf(rel) is { } app)
        {
            if (decisive && _decided.Add(app)) _apps[app] = reason;
            else _apps[app] ??= reason;
        }
        else _everywhere ??= reason;
    }

    private readonly HashSet<string> _decided = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 樣式引用的路徑對得上掃描範圍裡的某個檔嗎。<c>avares://Assembly/Styles/A.axaml</c> 與 <c>/Styles/A.axaml</c>
    /// 都只比後面的路徑 —— 組件名稱靜態對不起來，所以同名的路徑就算數（掃描範圍裡有那個檔，它的樣式本來就會被收進來）。
    /// </summary>
    private static bool Inside(string? source, List<string> rels)
    {
        if (string.IsNullOrWhiteSpace(source)) return false;
        var s = source.Trim();
        if (OfficialControlThemes.Any(p => s.StartsWith(p, StringComparison.OrdinalIgnoreCase))
            && (s.Contains("Fluent", StringComparison.OrdinalIgnoreCase) || s.Contains("Simple", StringComparison.OrdinalIgnoreCase)))
            return true;
        if (s.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
        {
            var slash = s.IndexOf('/', "avares://".Length);
            if (slash < 0) return false;
            s = s[slash..];
        }
        s = s.TrimStart('/');
        if (s.Length == 0) return false;
        return rels.Any(r => r.EndsWith("/" + s, StringComparison.OrdinalIgnoreCase) || r.Equals(s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Avalonia 官方另外發的控制項套件，它們的 Fluent 主題只替自己的控制項（ColorPicker、DataGrid…）定義外觀 ——
    /// 那些控制項這一版本來就沒建模（量不到）。引用它們不算「從外面引進不知道的樣式」。
    /// 語料：sukiui 的 App.axaml 引用 ColorPicker 的 Fluent 主題，第一版因此把整個 App 擋掉。
    /// </summary>
    private static readonly string[] OfficialControlThemes =
    [
        "avares://Avalonia.Controls.ColorPicker/",
        "avares://Avalonia.Controls.DataGrid/",
        "avares://Avalonia.Controls.TreeDataGrid/",
    ];

    private static string? TypeOfMarkup(string key)
    {
        var m = TypeMarkup().Match(key);
        return m.Success ? m.Groups[1].Value : null;
    }

    private void AddStyle(XElement style, string rel, string? scope)
    {
        XNamespace ava = AvaloniaNs;
        var setters = style.Elements(ava + "Setter")
            .Concat(style.Elements(ava + "Style.Setters").Elements(ava + "Setter"))
            .Select(s => ((string?)s.Attribute("Property"))?.Trim())
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => p!)
            .ToList();
        var affecting = setters.Where(p => !Harmless.Contains(p) && !Harmless.Contains(Last(p))).ToList();
        if (affecting.Count == 0) return;

        // 巢狀的樣式（Selector="^:pointerover"）指的是外層的目標
        var selector = (string)style.Attribute("Selector")!;
        for (var outer = style.Parent; selector.TrimStart().StartsWith('^') && outer is not null; outer = outer.Parent)
            if (outer.Name == ava + "Style" && outer.Attribute("Selector") is { } os) selector = os.Value;
            else if (outer.Name == ava + "ControlTheme" && outer.Attribute("TargetType") is { } tt) selector = tt.Value.Trim();

        if (selector.Length > MaxSelectorLength)
        {
            Global(rel, $"an Avalonia style in {rel} has a selector longer than {MaxSelectorLength} characters");
            return;
        }
        var inherits = affecting.Any(p => Inherited.Contains(p) || Inherited.Contains(Last(p)));
        var reason = $"an Avalonia style (Selector=\"{selector.Trim()}\" in {rel}) sets {string.Join(", ", affecting.Distinct())}";
        foreach (var alternative in SplitTopLevel(selector, ','))
            if (!AddRule(rel, Target(alternative, inherits, reason) with { Scope = scope })) return;
    }

    /// <summary>加一條規則；規則太多就改成把整個範圍擋下來，回 false 讓呼叫端停手。</summary>
    private bool AddRule(string rel, Rule rule)
    {
        if (_rules.Count >= MaxRules)
        {
            Global(rel, $"the project has more than {MaxRules} Avalonia style rules");
            return false;
        }
        var key = rule.Type ?? "*";
        if (!_byType.TryGetValue(key, out var bucket)) _byType[key] = bucket = [];
        bucket.Add(_rules.Count);
        _rules.Add(rule);
        return true;
    }

    private static string Last(string property) => property.Contains('.') ? property[(property.LastIndexOf('.') + 1)..] : property;

    /// <summary>選擇器的一個選項 → 它擋的元素（最後一段；有 /template/ 時是範本的擁有者）。認不得就擋全部。</summary>
    private static Rule Target(string alternative, bool inherits, string reason)
    {
        var s = alternative;
        var t = s.IndexOf("/template/", StringComparison.Ordinal);
        if (t >= 0) s = s[..t];
        var segments = SplitTopLevel(s.Replace('>', ' '), ' ');
        var last = segments.Count == 0 ? "" : segments[^1];
        if (last.Length == 0 || last.StartsWith('^')) return new Rule(null, [], null, inherits, reason, null);

        // :is(...)、:not(...) 這類跟型別繼承有關的：不知道會比對到誰 → 擋全部
        if (last.Contains(":is(", StringComparison.Ordinal)) return new Rule(null, [], null, inherits, reason, null);

        var noParens = Parens().Replace(last, "");
        var type = TypeHead().Match(noParens) is { Success: true } m ? m.Groups[1].Value : null;
        var classes = ClassToken().Matches(noParens).Select(c => c.Groups[1].Value).ToArray();
        var name = NameToken().Match(noParens) is { Success: true } n ? n.Groups[1].Value : null;
        return new Rule(type, classes, name, inherits, reason, null);
    }

    /// <summary>照分隔字元切開，括號裡的不切。</summary>
    private static List<string> SplitTopLevel(string s, char separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')') depth = Math.Max(0, depth - 1);
            else if (s[i] == separator && depth == 0)
            {
                if (s[start..i].Trim() is { Length: > 0 } p) parts.Add(p);
                start = i + 1;
            }
        }
        if (s[start..].Trim() is { Length: > 0 } tail) parts.Add(tail);
        return parts;
    }

    /// <summary>
    /// 這個 Avalonia 元素（改寫前、名字還在 Avalonia 命名空間裡）被哪條規則擋下來；
    /// <paramref name="inheritedOnly"/> 只問「會往下繼承」的規則（給子孫用）。
    /// </summary>
    internal string? ReasonFor(XElement el, string rel, bool inheritedOnly = false)
    {
        var local = el.Name.LocalName;
        var app = AppOf(rel);
        if (!inheritedOnly && app is not null && _ursaApps.Contains(app) && UrsaRestyled.Contains(local)
            && el.Ancestors().FirstOrDefault(a => a.Name.NamespaceName == UrsaNamespace && UrsaContainers.Contains(a.Name.LocalName)) is { } container)
            return $"UrsaSemiTheme restyles the {local} inside Ursa's {container.Name.LocalName}";
        var classes = ClassesOf(el, out var boundClasses);
        var elName = (string?)el.Attribute("Name") ?? (string?)el.Attribute(XName.Get("Name", XamlNs));
        var best = int.MaxValue;
        foreach (var key in new[] { local, "*" })
        {
            if (!_byType.TryGetValue(key, out var bucket)) continue;
            foreach (var i in bucket)
            {
                if (i >= best) break;   // 桶內照位置排好的，後面不會更前面
                if (Matches(_rules[i], local, app, classes, boundClasses, elName, inheritedOnly)) { best = i; break; }
            }
        }
        return best == int.MaxValue ? null : _rules[best].Reason;
    }

    private static bool Matches(Rule r, string local, string? app, HashSet<string> classes, bool boundClasses, string? elName, bool inheritedOnly)
    {
        if (inheritedOnly && !r.Inherits) return false;
        if (r.Scope is not null && !string.Equals(r.Scope, app, StringComparison.OrdinalIgnoreCase)) return false;
        if (r.Type is not null && !string.Equals(r.Type, local, StringComparison.Ordinal)) return false;
        if (r.Name is not null && !string.Equals(r.Name, elName, StringComparison.Ordinal)) return false;
        return boundClasses || r.Classes.All(classes.Contains);
    }

    /// <summary>元素的 Classes。有綁定或用 Classes.xxx 條件式寫法時，回傳 bound = true（可能有任何一個）。</summary>
    private static HashSet<string> ClassesOf(XElement el, out bool bound)
    {
        bound = false;
        var set = new HashSet<string>(StringComparer.Ordinal);
        if ((string?)el.Attribute("Classes") is { } list)
        {
            if (list.TrimStart().StartsWith('{')) bound = true;
            else foreach (var c in list.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)) set.Add(c);
        }
        foreach (var a in el.Attributes())
            if (a.Name.Namespace == XNamespace.None && a.Name.LocalName.StartsWith("Classes.", StringComparison.Ordinal))
                set.Add(a.Name.LocalName["Classes.".Length..]);
        return set;
    }

    [GeneratedRegex(@"^\s*\{\s*x:Type\s+(?:\w+:)?(\w+)\s*\}\s*$")]
    private static partial Regex TypeMarkup();

    [GeneratedRegex(@"\([^()]*\)")]
    private static partial Regex Parens();

    [GeneratedRegex(@"^(?:\w+\|)?([A-Za-z_]\w*)")]
    private static partial Regex TypeHead();

    [GeneratedRegex(@"\.([\w-]+)")]
    private static partial Regex ClassToken();

    [GeneratedRegex(@"#([\w-]+)")]
    private static partial Regex NameToken();
}
