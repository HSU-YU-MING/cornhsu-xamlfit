using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace XamlFit.Core.Xaml;

/// <summary>
/// 把一份 Avalonia 的 XAML 改寫成 WPF 版面引擎讀得懂的形狀（ROADMAP 0.x 第 6 項）。
///
/// 為什麼是改寫、不是另寫一支引擎：Grid、StackPanel、DockPanel、Border、Margin、Padding、對齊與換行，
/// Avalonia 跟 WPF 排出來的寬度一樣 —— 那不是推論，是 <c>prototype/AvaloniaOracle --layout</c>
/// 拿同一段 XAML 給 Avalonia（headless＋Skia）與這支工具，逐案比對出來的。一樣的部分共用一支引擎；
/// 不一樣的部分（外框、字型、預設字級、視窗外框）由 Avalonia 自己的表給。
///
/// ⚠ **只改名比對過的元素**（<see cref="Mapped"/>）。其他 Avalonia 元素搬進
///   <see cref="UnmodelledNamespace"/>：內距表查不到 → 它是擋路者，它裡面的字量不到。
///   這是刻意的方向 —— 把沒比對過的元素當成 WPF 的同名元素，量錯的時候錯在「看起來裝得下」那一邊。
/// ⚠ 比對過的元素也有 WPF 沒有的設定（StackPanel 的 Spacing、Grid 的 ColumnSpacing、TextBlock 的 LetterSpacing…）。
///   能換算成 WPF 寫法的就換（Spacing → 子元素的左邊距），換不了的（綁定、資源）整個元素搬進「沒建模」。
/// </summary>
public static class AvaloniaRewrite
{
    public const string AvaloniaNamespace = "https://github.com/avaloniaui";
    private const string WpfNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>
    /// 沒有建模的 Avalonia 元素住的命名空間。URI 的 <c>?</c> 後面是原因，<see cref="Layout.ChromeTable"/> 讀出來寫進報告。
    /// </summary>
    public const string UnmodelledNamespace = "urn:xamlfit:avalonia-unmodelled";

    /// <summary>
    /// 改名成 WPF 同名元素的 Avalonia 元素 → WPF 的名字。每一個都在 AvaloniaOracle 的 --layout 有案例。
    /// Panel → Grid：Avalonia 的 Panel 把每個子元素都排成跟自己一樣大，就是 WPF 單格 Grid 的行為。
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Mapped = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Window"] = "Window",
        ["UserControl"] = "UserControl",
        ["Grid"] = "Grid",
        ["ColumnDefinition"] = "ColumnDefinition",
        ["RowDefinition"] = "RowDefinition",
        ["Panel"] = "Grid",
        ["StackPanel"] = "StackPanel",
        ["DockPanel"] = "DockPanel",
        ["WrapPanel"] = "WrapPanel",
        ["Canvas"] = "Canvas",
        ["Border"] = "Border",
        ["ScrollViewer"] = "ScrollViewer",
        ["ContentControl"] = "ContentControl",
        ["TextBlock"] = "TextBlock",
        ["Run"] = "Run",
        ["Span"] = "Span",
        ["Bold"] = "Bold",
        ["Italic"] = "Italic",
        ["Underline"] = "Underline",
        ["LineBreak"] = "LineBreak",
        ["Button"] = "Button",
        ["ToggleButton"] = "ToggleButton",
        ["RepeatButton"] = "RepeatButton",
        ["CheckBox"] = "CheckBox",
        ["RadioButton"] = "RadioButton",
        ["Label"] = "Label",
        ["TextBox"] = "TextBox",
    };

    /// <summary>
    /// 比對過的元素上、WPF 沒有而且會改變寬度的設定。值是 0（或沒寫）就沒影響；其他值這一版不建模。
    /// Spacing 不在這裡：StackPanel 的 Spacing 換算得出來（見 <see cref="Rewrite"/>）。
    /// </summary>
    private static readonly (string Element, string Attribute)[] UnmodelledSettings =
    [
        ("Grid", "ColumnSpacing"),
        ("DockPanel", "HorizontalSpacing"),
        ("WrapPanel", "ItemSpacing"),
        ("TextBlock", "LetterSpacing"),
        ("TextBox", "LetterSpacing"),
        ("TextBlock", "FontFeatures"),
        ("Run", "LetterSpacing"),
        ("Span", "LetterSpacing"),
    ];

    /// <summary>任何元素上寫了就不知道會怎麼畫的設定（換掉整個控制項主題）。</summary>
    private static readonly string[] AlwaysUnmodelled = ["Theme"];

    /// <summary>
    /// 改寫。回傳 false 表示沒有根元素，文件不動。
    /// </summary>
    /// <param name="project">專案層級的主題與樣式（<see cref="AvaloniaProject"/>）。null = 只看這份檔案（測試與對照程式用）。</param>
    /// <param name="rel">這份檔案在掃描範圍裡的相對路徑：主題與樣式照它屬於哪個 App 套。</param>
    /// <param name="themeWeights">主題畫字用的字重（<see cref="Layout.ChromeTable.FontWeights"/>）：沒寫字重的元素補上。</param>
    public static bool Rewrite(XDocument doc, AvaloniaProject? project = null, string rel = "",
        IReadOnlyDictionary<string, int>? themeWeights = null)
    {
        if (doc.Root is not { } root) return false;
        XNamespace ava = AvaloniaNamespace;

        // 設計期的東西：<Design.PreviewWith> 裡的控制項只在設計工具裡出現，<Design.DataContext> 是假資料
        foreach (var design in root.DescendantsAndSelf().Where(e => e.Name.LocalName.StartsWith("Design.", StringComparison.Ordinal)).ToList())
            design.Remove();

        // 專案的樣式擋下來的元素：要在改名之前算（選擇器比對的是 Avalonia 的名字），會繼承的字型往下傳
        var styled = new Dictionary<XElement, string>();
        if (project is not null)
        {
            var inherited = new Dictionary<XElement, string>();
            var scope = project.ScopeReason(rel);
            foreach (var el in root.DescendantsAndSelf())
            {
                if (el.Name.LocalName.Contains('.', StringComparison.Ordinal)) continue;   // 屬性元素
                var fromParent = el.Parent is { } p && Owner(p) is { } owner && inherited.TryGetValue(owner, out var r) ? r : null;
                // 整個範圍已經擋下來的話，每個元素的答案都是 scope，不用再跟規則逐條比（那是 元素數 × 規則數）
                if (scope is not null) { styled[el] = scope; continue; }
                if ((project.ReasonFor(el, rel) ?? fromParent) is { } why) styled[el] = why;
                if ((project.ReasonFor(el, rel, inheritedOnly: true) ?? fromParent) is { } down) inherited[el] = down;
            }
        }

        var escaped = new Dictionary<string, XNamespace>(ReferenceEqualityComparer.Instance);
        foreach (var el in root.DescendantsAndSelf().ToList())
        {
            if (el.Name.Namespace != ava) continue;

            var local = el.Name.LocalName;
            var dot = local.IndexOf('.');
            var head = dot < 0 ? local : local[..dot];

            if (dot >= 0)
            {
                // 屬性元素跟著擁有者走：<Grid.ColumnDefinitions> 的擁有者改名了它就改名，否則留在 Avalonia 命名空間（沒人讀）
                if (Mapped.TryGetValue(head, out var ownerTarget)) el.Name = XName.Get(ownerTarget + local[dot..], WpfNamespace);
                continue;
            }

            if (!Mapped.TryGetValue(local, out var target))
            {
                el.Name = Unmodelled(local, $"XamlFit does not model Avalonia's {local} yet");
                continue;
            }

            if (styled.TryGetValue(el, out var styleReason))
            {
                // ⚠ 專案給的原因是同一個字串物件給一大群元素（整個範圍的 scope、一條規則的 Reason），而且可以很長
                //   （StyleInclude 的 Source 原樣抄進去）：每個原因只轉義一次（資安掃描 F47）。以物件為鍵 ——
                //   同一個物件的內容一定一樣，答案跟每次重算相同；內容一樣的不同物件只是各算一次。
                if (!escaped.TryGetValue(styleReason, out var ns)) escaped[styleReason] = ns = UnmodelledNs(styleReason);
                el.Name = ns.GetName(local);
                continue;
            }

            if (WhyUnmodelled(el, local) is { } why)
            {
                el.Name = Unmodelled(local, why);
                continue;
            }

            el.Name = XName.Get(target, WpfNamespace);
            ThemeWeight(el, local, themeWeights);
            Visibility(el);
            FontFamily(el);
            if (local == "Grid") ExpandDefinitions(el);
        }

        // Spacing 最後換：要等子元素的名字都改好，才分得出誰是子元素、誰是屬性元素
        foreach (var panel in root.DescendantsAndSelf().Where(e => e.Name == XName.Get("StackPanel", WpfNamespace)).ToList())
            Spacing(panel);

        return true;
    }

    /// <summary>屬性元素（&lt;Grid.Children&gt; 那一層）跳過，找真正的父元素。</summary>
    private static XElement? Owner(XElement el)
    {
        for (var cur = (XElement?)el; cur is not null; cur = cur.Parent)
            if (!cur.Name.LocalName.Contains('.', StringComparison.Ordinal)) return cur;
        return null;
    }

    /// <summary>
    /// 主題用自己的字重畫這種控制項的字（SemiTheme 的 Button 600）：那是樣式的 Setter，本地值蓋得過、容器繼承的蓋不過，
    /// 所以元素自己沒寫的就補上主題的（裡面的字照常從它繼承）。不補的話照 400 量 → 字量窄、旁邊的元素多給空間（漏報那一邊）。
    /// </summary>
    private static void ThemeWeight(XElement el, string local, IReadOnlyDictionary<string, int>? themeWeights)
    {
        if (themeWeights is null || !themeWeights.TryGetValue(local, out var weight)) return;
        if (el.Attributes().Any(a => a.Name.LocalName is "FontWeight" or "TextElement.FontWeight")) return;
        if (el.Elements().Any(c => c.Name.LocalName.EndsWith(".FontWeight", StringComparison.Ordinal))) return;
        el.SetAttributeValue("FontWeight", Layout.ThemeProfiles.WeightName(weight));
    }

    private static XName Unmodelled(string local, string why) => UnmodelledNs(why).GetName(local);

    private static XNamespace UnmodelledNs(string why) => XNamespace.Get(UnmodelledNamespace + "?" + Uri.EscapeDataString(why));

    /// <summary>
    /// <see cref="UnmodelledNamespace"/> 的命名空間帶的原因；不是那個命名空間就是 null。
    /// 一律以 "Avalonia: " 開頭：報告靠它把這類原因跟 WPF 的分開（宣告 chrome 解決不了它們）。
    /// </summary>
    /// <remarks>
    /// ⚠ 內距表每查一個元素就問一次，而同一個原因的元素共用同一個命名空間字串（XNamespace 是同一個物件）：
    ///   解開的結果以那個字串物件為鍵記住（資安掃描 F47：原因可以很長，不能每個元素各解一次、各留一份）。
    ///   同一個物件的內容一定一樣，答案跟每次重算相同；弱參照的表，命名空間不用了就跟著回收。
    /// </remarks>
    public static string? UnmodelledReason(string ns)
    {
        if (!ns.StartsWith(UnmodelledNamespace, StringComparison.Ordinal)) return null;
        return Unescaped.GetValue(ns, static n =>
        {
            var q = n.IndexOf('?');
            return ReasonPrefix + (q < 0 ? "XamlFit does not model this element yet" : Uri.UnescapeDataString(n[(q + 1)..]));
        });
    }

    private static readonly ConditionalWeakTable<string, string> Unescaped = new();

    /// <summary>Avalonia 這一趟擋下來的原因的開頭。</summary>
    public const string ReasonPrefix = "Avalonia: ";

    private static string? WhyUnmodelled(XElement el, string local)
    {
        foreach (var name in AlwaysUnmodelled)
            if (el.Attribute(name) is not null) return $"its {name} replaces the control theme";

        foreach (var (element, attribute) in UnmodelledSettings)
        {
            if (element != local || el.Attribute(attribute) is not { } a) continue;
            if (double.TryParse(a.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v == 0) continue;
            if (attribute == "FontFeatures" && a.Value.Trim().Length == 0) continue;
            return $"Avalonia's {local}.{attribute} is not modelled";
        }

        // Fluent 的捲軸預設自動隱藏、疊在內容上（寬度 0）；AllowAutoHide=False 時它佔 16 px（AvaloniaOracle --layout 實量）
        if (local == "ScrollViewer" && el.Attribute("AllowAutoHide") is { } autoHide && !autoHide.Value.Trim().Equals("True", StringComparison.OrdinalIgnoreCase))
            return "its scroll bar takes space when AllowAutoHide is not True";

        if (local == "StackPanel" && el.Attribute("Spacing") is { } spacing && IsHorizontal(el)
            && !double.TryParse(spacing.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return "its Spacing is not a literal number";

        return null;
    }

    /// <summary>
    /// Avalonia 的字型 URI → 家族名：<c>fonts:Inter#Inter</c>、<c>avares://App/Assets/Fonts#Nunito</c> 的家族是 # 後面那段。
    /// 後備清單（逗號分隔）每一段各自換。<c>$Default</c>（平台的預設字型）留著：度量檔裡沒有這個家族 → 量不到，不猜是哪一支。
    /// </summary>
    private static void FontFamily(XElement el)
    {
        if (el.Attribute("FontFamily") is not { } a || a.Value.TrimStart().StartsWith('{')) return;
        a.Value = string.Join(", ", a.Value.Split(',').Select(p => p.Trim()).Select(p => p.Contains('#') ? p[(p.LastIndexOf('#') + 1)..].Trim() : p));
    }

    /// <summary>Avalonia 的 <c>IsVisible</c> → WPF 的 <c>Visibility</c>。綁定照樣搬過去（引擎把綁定的 Visibility 當成看得見，保守的那一邊）。</summary>
    private static void Visibility(XElement el)
    {
        if (el.Attribute("IsVisible") is not { } a) return;
        var v = a.Value.Trim();
        var mapped = v.Equals("False", StringComparison.OrdinalIgnoreCase) ? "Collapsed"
            : v.Equals("True", StringComparison.OrdinalIgnoreCase) ? "Visible"
            : v;
        a.Remove();
        if (el.Attribute("Visibility") is null) el.SetAttributeValue("Visibility", mapped);
    }

    /// <summary>
    /// <c>ColumnDefinitions="Auto,*,2*"</c>（Avalonia 的簡寫）→ WPF 的 <c>&lt;Grid.ColumnDefinitions&gt;</c>。
    /// 分隔可以是逗號或空白。已經有屬性元素的寫法就不動。
    /// </summary>
    private static void ExpandDefinitions(XElement grid)
    {
        foreach (var (attr, kind, size) in new[] { ("ColumnDefinitions", "ColumnDefinition", "Width"), ("RowDefinitions", "RowDefinition", "Height") })
        {
            if (grid.Attribute(attr) is not { } a) continue;
            a.Remove();
            var holder = XName.Get("Grid." + attr, WpfNamespace);
            if (grid.Element(holder) is not null) continue;
            var parts = a.Value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            grid.AddFirst(new XElement(holder, parts.Select(p => new XElement(XName.Get(kind, WpfNamespace), new XAttribute(size, p)))));
        }
    }

    private static bool IsHorizontal(XElement panel) =>
        string.Equals((string?)panel.Attribute("Orientation"), "Horizontal", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 水平 StackPanel 的 <c>Spacing</c> → 第二個起每個子元素的左邊距多加 Spacing。
    /// Avalonia 只在看得見的子元素之間加；這裡第二個起一律加 —— 第一個被藏起來時多扣一份，那是保守的方向。
    /// 子元素的 Margin 讀不出來（綁定、資源）就不能加，整個 StackPanel 搬進「沒建模」。
    /// 垂直的 Spacing 是垂直方向的間距，跟寬度無關，直接拿掉。
    /// </summary>
    private static void Spacing(XElement panel)
    {
        if (panel.Attribute("Spacing") is not { } a) return;
        a.Remove();
        if (!IsHorizontal(panel)) return;
        if (!double.TryParse(a.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var gap) || gap == 0) return;

        var children = panel.Elements().Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal)).Skip(1).ToList();
        var margins = new List<(XElement Child, double[] Margin)>();
        foreach (var child in children)
        {
            if (ParseThickness((string?)child.Attribute("Margin") ?? "0") is not { } m)
            {
                panel.Name = Unmodelled("StackPanel", "its Spacing applies to a child whose Margin is not a literal");
                return;
            }
            margins.Add((child, m));
        }

        foreach (var (child, m) in margins)
            child.SetAttributeValue("Margin", string.Join(",", new[] { m[0] + gap, m[1], m[2], m[3] }.Select(v => v.ToString(CultureInfo.InvariantCulture))));
    }

    /// <summary>"8"、"8,4"、"1,2,3,4"（逗號或空白分隔）→ 左上右下。讀不出來是 null。</summary>
    internal static double[]? ParseThickness(string s)
    {
        var parts = s.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var v = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return null;
        return v.Length switch
        {
            1 => [v[0], v[0], v[0], v[0]],
            2 => [v[0], v[1], v[0], v[1]],
            4 => v,
            _ => null,
        };
    }
}
