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

    /// <summary>App 資料夾（跟 <see cref="_apps"/> 的鍵同一份、同樣的大小寫）：<see cref="AppOf"/> 用它拿回存著的那個字串。</summary>
    private readonly HashSet<string> _appDirs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary><see cref="AppOf"/> 的答案，以相對路徑為鍵。</summary>
    private readonly Dictionary<string, string?> _appOf = new(StringComparer.Ordinal);

    private void AddApp(string dir)
    {
        _apps.TryAdd(dir, null);
        _appDirs.Add(dir);
        _appOf.Clear();
    }

    /// <summary>
    /// 最近的、在這個檔案之上（或同一層）的 App 資料夾。
    /// ⚠ 不逐一比對每個 App（那是 元素數 × App 數：改寫時每個元素問兩次，資安掃描 F52）：App 資料夾都是 <see cref="Dir"/>
    ///   給的（"" 或以 / 結尾），所以「dir 以它開頭」等於「它是 dir 在某個 / 之後切開的前綴」—— 從 dir 自己往上一層一層查，
    ///   第一個查到的就是最長的那個，跟逐一比、取最長的答案相同（大小寫一樣不分，回傳的是存著的那個字串）。
    ///   答案只跟路徑與 App 清單有關，記在 <see cref="_appOf"/>；清單一改（<see cref="AddApp"/>）就清掉。
    /// </summary>
    private string? AppOf(string rel)
    {
        if (_appOf.TryGetValue(rel, out var cached)) return cached;
        var dir = Dir(rel);
        string? best = null;
        for (var end = dir.Length; ; end = end <= 1 ? 0 : dir.LastIndexOf('/', end - 2) + 1)
        {
            if (_appDirs.TryGetValue(dir[..end], out var app)) { best = app; break; }
            if (end == 0) break;
        }
        _appOf[rel] = best;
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
        var rels = PathSuffixes(docs.Select(d => d.Rel.Replace('\\', '/')));
        XNamespace ava = AvaloniaNs;
        XNamespace x = XamlNs;
        XNamespace semi = SemiNamespace;

        var apps = docs.Where(d => d.Doc.Root?.Name == ava + "Application").ToList();
        foreach (var (_, rel) in apps) project.AddApp(Dir(rel));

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
    /// <param name="rels">掃描範圍裡每個路徑本身與它每一個 / 之後的尾段（<see cref="PathSuffixes"/>）。</param>
    private static bool Inside(string? source, HashSet<string> rels)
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
        return rels.Contains(s);
    }

    /// <summary>
    /// 每個路徑本身、加上它每一個 / 之後的尾段（"a/b/C.axaml" → 它自己、"b/C.axaml"、"C.axaml"），大小寫不分。
    /// ⚠ 「某個路徑等於 s，或以 "/" + s 結尾」就是「s 在這一組裡」—— 跟逐一比每個路徑的答案相同，
    ///   但每個引用只查一次，不是 引用數 × 檔案數（資安掃描 F36）。
    /// </summary>
    private static HashSet<string> PathSuffixes(IEnumerable<string> rels)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rels)
        {
            set.Add(r);
            for (var i = r.IndexOf('/'); i >= 0; i = r.IndexOf('/', i + 1)) set.Add(r[(i + 1)..]);
        }
        return set;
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
        _index = null;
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
        // ⚠ 重複的類別（.a.a.a…）去掉：比的是「元素有沒有這些類別」，重複的不改答案，卻讓每次比對多查幾百次（資安掃描 F15）
        var classes = ClassToken().Matches(noParens).Select(c => c.Groups[1].Value).Distinct(StringComparer.Ordinal).ToArray();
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
        if (UrsaReason(el, local, app, inheritedOnly) is { } ursa) return ursa;
        var classes = ClassesOf(el, out var boundClasses);
        var elName = (string?)el.Attribute("Name") ?? (string?)el.Attribute(XName.Get("Name", XamlNs));

        var index = _index ??= BuildIndex();
        var best = int.MaxValue;
        foreach (var type in new[] { local, "*" })
        {
            if (!index[inheritedOnly ? 1 : 0].TryGetValue(type, out var byScope)) continue;
            if (byScope.Unscoped is { } unscoped) best = unscoped.First(best, _rules, local, app, classes, boundClasses, elName, inheritedOnly);
            if (app is not null && byScope.Scoped.TryGetValue(app, out var scoped)) best = scoped.First(best, _rules, local, app, classes, boundClasses, elName, inheritedOnly);
        }
        return best == int.MaxValue ? null : _rules[best].Reason;
    }

    /// <summary>
    /// <see cref="ReasonFor"/> 不靠索引、逐條比的版本（索引之前的寫法）。只給測試拿來對答案：兩個在任何輸入都要一樣。
    /// </summary>
    internal string? ReasonForByScan(XElement el, string rel, bool inheritedOnly = false)
    {
        var local = el.Name.LocalName;
        var app = AppOf(rel);
        if (UrsaReason(el, local, app, inheritedOnly) is { } ursa) return ursa;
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

    private string? UrsaReason(XElement el, string local, string? app, bool inheritedOnly) =>
        !inheritedOnly && app is not null && _ursaApps.Contains(app) && UrsaRestyled.Contains(local)
            && el.Ancestors().FirstOrDefault(a => a.Name.NamespaceName == UrsaNamespace && UrsaContainers.Contains(a.Name.LocalName)) is { } container
            ? $"UrsaSemiTheme restyles the {local} inside Ursa's {container.Name.LocalName}"
            : null;

    // ── 規則的索引（資安掃描 F51）──
    // 逐條比是 元素數 × 規則數：沒有型別的規則（.c1,.c2,…）全在 "*" 那一桶，一個沒有類別的 <Border/> 也要跟幾千條比過兩次。
    // ⚠ 索引只**剔除不可能比到的規則**，留下來的照樣用 Matches 判、照位置取最前面那條 —— 答案跟逐條比一模一樣：
    //   1. 先依「型別、所屬 App、只問會繼承的嗎」分桶：桶裡每一條在這三項都已經過關（Matches 的前三個條件）。
    //   2. 同一桶裡名字與類別集合都一樣的規則，對任何元素的答案都一樣 —— 只有最前面那條可能是答案，後面的不放進索引。
    //   3. 剩下的規則掛在它的一個「條件」底下（#名字 或 .類別，挑桶裡最少規則共用的那個）：元素沒有那個名字／類別，
    //      Matches 一定是 false（名字要相等、類別要全有）。所以元素只需要看「它有的名字與類別」底下的那幾串。
    //   4. 元素的 Classes 是綁定時類別不算條件（Matches 的 boundClasses）：只剩名字，答案是沒有名字的第一條、
    //      或名字相同的第一條。
    // 索引在第一次比對時建，加了規則（AddRule）就作廢。

    private Dictionary<string, ScopeBuckets>[]? _index;

    /// <summary>同一個型別（或 "*"）底下，依規則所屬的 App 分桶。</summary>
    private sealed class ScopeBuckets
    {
        public Bucket? Unscoped;
        public readonly Dictionary<string, Bucket> Scoped = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <returns>[0] 全部的規則（問一般的元素），[1] 只有會繼承的（問子孫，<c>inheritedOnly</c>）。</returns>
    private Dictionary<string, ScopeBuckets>[] BuildIndex()
    {
        var index = new[] { new Dictionary<string, ScopeBuckets>(StringComparer.Ordinal), new Dictionary<string, ScopeBuckets>(StringComparer.Ordinal) };
        var buckets = new List<Bucket>();
        for (var i = 0; i < _rules.Count; i++)
        {
            var r = _rules[i];
            foreach (var family in r.Inherits ? new[] { 0, 1 } : new[] { 0 })
            {
                var type = r.Type ?? "*";
                if (!index[family].TryGetValue(type, out var byScope)) index[family][type] = byScope = new ScopeBuckets();
                Bucket? bucket;
                if (r.Scope is null) bucket = byScope.Unscoped ??= Track(new Bucket(), buckets);
                else if (!byScope.Scoped.TryGetValue(r.Scope, out bucket)) byScope.Scoped[r.Scope] = bucket = Track(new Bucket(), buckets);
                bucket.Add(i, r);
            }
        }
        foreach (var bucket in buckets) bucket.Build(_rules);
        return index;
    }

    private static Bucket Track(Bucket bucket, List<Bucket> all)
    {
        all.Add(bucket);
        return bucket;
    }

    /// <summary>型別、App、會不會繼承都相同的一群規則。位置由小到大加進來。</summary>
    private sealed class Bucket
    {
        private readonly List<int> _ids = [];
        private readonly HashSet<string> _signatures = new(StringComparer.Ordinal);

        /// <summary>沒有名字也沒有類別的第一條：這一桶的每個元素都比得到它。</summary>
        private int _plain = int.MaxValue;

        private readonly Dictionary<string, List<int>> _byName = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<int>> _byClass = new(StringComparer.Ordinal);

        /// <summary>元素的類別是綁定時：沒有名字的第一條、各個名字的第一條。</summary>
        private int _nameless = int.MaxValue;
        private readonly Dictionary<string, int> _firstByName = new(StringComparer.Ordinal);

        public void Add(int id, Rule rule)
        {
            if (rule.Name is null) _nameless = Math.Min(_nameless, id);
            else _firstByName.TryAdd(rule.Name, id);
            // 名字與類別集合一樣的後來者永遠不會是最前面那條（第 2 點）。'#'、'.' 不會出現在名字與類別裡（[\w-]+），拼起來不會撞
            var signature = (rule.Name is null ? "" : "#" + rule.Name) + string.Concat(rule.Classes.Order(StringComparer.Ordinal).Select(c => "." + c));
            if (_signatures.Add(signature)) _ids.Add(id);
        }

        public void Build(List<Rule> rules)
        {
            var shared = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var id in _ids)
                foreach (var atom in Atoms(rules[id]))
                    shared[atom] = shared.GetValueOrDefault(atom) + 1;
            foreach (var id in _ids)
            {
                string? pick = null;
                foreach (var atom in Atoms(rules[id]))
                    if (pick is null || shared[atom] < shared[pick]) pick = atom;
                if (pick is null) _plain = Math.Min(_plain, id);
                else
                {
                    var map = pick[0] == '#' ? _byName : _byClass;
                    if (!map.TryGetValue(pick[1..], out var list)) map[pick[1..]] = list = [];
                    list.Add(id);
                }
            }
            _signatures.Clear();
        }

        private static IEnumerable<string> Atoms(Rule r)
        {
            if (r.Name is not null) yield return "#" + r.Name;
            foreach (var c in r.Classes) yield return "." + c;
        }

        /// <summary>這一桶裡比得到這個元素、位置在 <paramref name="best"/> 之前的第一條；沒有就回 <paramref name="best"/>。</summary>
        public int First(int best, List<Rule> rules, string local, string? app, HashSet<string> classes, bool boundClasses, string? elName, bool inheritedOnly)
        {
            if (boundClasses)
            {
                best = Math.Min(best, _nameless);
                if (elName is not null && _firstByName.TryGetValue(elName, out var named)) best = Math.Min(best, named);
                return best;
            }
            best = Math.Min(best, _plain);
            if (elName is not null && _byName.TryGetValue(elName, out var byName)) best = Scan(byName);
            foreach (var c in classes)
                if (_byClass.TryGetValue(c, out var byClass)) best = Scan(byClass);
            return best;

            int Scan(List<int> ids)
            {
                foreach (var i in ids)
                {
                    if (i >= best) break;   // 照位置排好的，後面不會更前面
                    if (Matches(rules[i], local, app, classes, boundClasses, elName, inheritedOnly)) return i;
                }
                return best;
            }
        }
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
