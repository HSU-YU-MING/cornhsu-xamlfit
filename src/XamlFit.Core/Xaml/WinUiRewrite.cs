using System.Globalization;
using System.Xml.Linq;

namespace XamlFit.Core.Xaml;

/// <summary>
/// 把一份 WinUI 3 的 XAML 改寫成這支工具的版面引擎讀得懂的形狀（跟 <see cref="AvaloniaRewrite"/> 同一個做法）。
///
/// WinUI 跟 WPF 共用同一個預設命名空間 URI，所以「改名」這一步不需要；要做的是反過來 ——
/// **沒在 <c>prototype/WinUiOracle --layout</c> 比對過的元素搬進 <see cref="UnmodelledNamespace"/>**，
/// 讓內距表查不到、變成擋路者。把沒比對過的 WinUI 元素當成 WPF 的同名元素，量錯的時候錯在「看起來裝得下」那一邊。
///
/// 比對過、但有 WPF 沒有的設定的元素，能換算成 WPF 寫法的就換：
///   - 水平 StackPanel 的 <c>Spacing</c> → 第二個起每個子元素的左邊距（跟 Avalonia 那支一樣）
///   - Grid 的 <c>ColumnSpacing</c> → 欄與欄之間插一欄固定寬，子元素的欄號 c → 2c、跨 k 欄 → 2k−1
///   - Grid／StackPanel 自己的 <c>Padding</c>、<c>BorderThickness</c>（WPF 的面板沒有）→ 外面包一層 Border，
///     版面相關的屬性搬到那一層
///   - <c>{x:Bind …}</c> → <c>{Binding …}</c>（都是執行期的資料，引擎當成讀不出來）；<c>{ThemeResource X}</c> → <c>{DynamicResource X}</c>
///   - <c>x:Uid="Hello"</c> → 文字屬性換成資源鍵 <c>Hello.Text</c>（.resw 的鍵就長這樣）。WinUI 執行時 .resw 的值蓋過 XAML 寫的字，
///     所以 XAML 上的字面值**不是**畫面上的字；照字面值量就是量錯的那一段字（XamlA11y 第十一輪量過：.resw 的贏，連空字串也贏）
/// 換不了的（TextBlock 的 CharacterSpacing、讀不出數字的 ColumnSpacing…）整個元素搬進「沒建模」。
/// 換過的 Spacing／ColumnSpacing 在 <see cref="ConsumedNamespace"/> 留一個記號：樣式也可能設它們（WidthResolver 看得到樣式、看不到改寫），
/// 有記號就知道是元素自己寫的、已經換過了。
/// </summary>
public static class WinUiRewrite
{
    private const string WpfNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    /// <summary>沒建模的 WinUI 元素住的命名空間。URI 的 <c>?</c> 後面是原因。</summary>
    public const string UnmodelledNamespace = "urn:xamlfit:winui-unmodelled";

    /// <summary>
    /// 改寫換掉的 Spacing／ColumnSpacing 留下的記號（屬性名同原本的，值是 <see cref="Applied"/> 或 <see cref="Dropped"/>）。
    /// <see cref="Dropped"/>：StackPanel 的 Orientation 不是元素自己寫的 Horizontal，所以 Spacing 沒換成邊距 ——
    /// 樣式讓它變成水平的時候，WidthResolver 要說量不到。
    /// </summary>
    public const string ConsumedNamespace = "urn:xamlfit:winui-consumed";

    public const string Applied = "applied";
    public const string Dropped = "dropped";
    public const string NotWritten = "none";

    /// <summary>WinUI 這一趟擋下來的原因的開頭（報告靠它把這類原因跟 WPF 的分開）。</summary>
    public const string ReasonPrefix = "WinUI: ";

    /// <summary>
    /// 比對過、照原名留著的 WinUI 元素。每一個都在 WinUiOracle 的 --layout 有案例（或是內距表量過的內容控制項）。
    /// </summary>
    public static readonly IReadOnlySet<string> Modelled = new HashSet<string>(StringComparer.Ordinal)
    {
        "Window", "Page", "UserControl",
        "Grid", "ColumnDefinition", "RowDefinition", "StackPanel", "Border", "ScrollViewer", "ContentControl", "Canvas",
        "TextBlock", "Run", "Span", "Bold", "Italic", "Underline", "LineBreak",
        "Button", "ToggleButton", "RepeatButton", "HyperlinkButton", "DropDownButton", "SplitButton", "ToggleSplitButton",
        "CheckBox", "RadioButton", "TextBox", "PasswordBox",
        // 關起來的框：選中項目的內容畫在 ComboBox 的 ContentPresenter 上，ComboBoxItem 自己的內距不在場（WidthResolver 坑 22 那段同樣適用）
        "ComboBox", "ComboBoxItem",
    };

    /// <summary>比對過的元素上、WPF 沒有而且會改變寬度的設定。值是 0（或沒寫）就沒影響。</summary>
    private static readonly (string Element, string Attribute)[] UnmodelledSettings =
    [
        ("TextBlock", "CharacterSpacing"),
        ("Run", "CharacterSpacing"),
        ("Span", "CharacterSpacing"),
        ("TextBox", "CharacterSpacing"),
        ("Button", "CharacterSpacing"),
        ("CheckBox", "CharacterSpacing"),
        ("RadioButton", "CharacterSpacing"),
    ];

    /// <summary>WinUI 的面板自己有、WPF 的面板沒有的內距（量過：Grid、StackPanel 的 Padding 與 BorderThickness 都會縮內容區）。</summary>
    private static readonly string[] PanelInsets = ["Padding", "BorderThickness"];

    /// <summary>包 Border 時從面板搬到 Border 上的屬性（決定這一塊在父層佔多大、在哪裡）。</summary>
    private static readonly string[] OuterLayout =
    [
        "Width", "MinWidth", "MaxWidth", "Height", "MinHeight", "MaxHeight", "Margin",
        "HorizontalAlignment", "VerticalAlignment", "Visibility",
        "Grid.Row", "Grid.Column", "Grid.RowSpan", "Grid.ColumnSpan",
    ];

    private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <param name="uidScope">x:Uid 的資源鍵前面加的專案範圍（<see cref="XamlScanner.UidScopeSeparator"/> 隔開）；
    /// null = 不加（對照程式、單元測試）。為什麼要加見 <c>XamlScanner.Resw.cs</c>。</param>
    public static bool Rewrite(XDocument doc, string? uidScope = null)
    {
        if (doc.Root is not { } root) return false;
        XNamespace wpf = WpfNamespace;
        XNamespace x = XamlNamespace;

        foreach (var el in root.DescendantsAndSelf())
            if (el.Attribute(x + "Uid") is { } uid) Uid(el, uid.Value.Trim(), uidScope);

        // 樣式或 VisualState 的 Setter 設 Grid.Column／ColumnSpan 時，子元素在哪一欄改寫時讀不到 —— ColumnSpacing 換不了。
        // 要在改名之前找：Setter 不在 Modelled 裡，改完名字就在別的命名空間了（這裡只看名字，不看命名空間）
        var columnsFromSetters = root.Descendants().Any(e => e.Name.LocalName == "Setter"
            && ((string?)e.Attribute("Property") ?? (string?)e.Attribute("Target") ?? "").Contains("Grid.Column", StringComparison.Ordinal));

        foreach (var el in root.DescendantsAndSelf().ToList())
        {
            foreach (var a in el.Attributes()) MarkupExtensions(a);

            if (el.Name.Namespace != wpf) continue;
            var local = el.Name.LocalName;
            var dot = local.IndexOf('.');
            var head = dot < 0 ? local : local[..dot];

            if (dot >= 0)
            {
                // 屬性元素跟著擁有者走：擁有者沒建模的話，它也搬過去（沒人讀）
                if (!Modelled.Contains(head)) el.Name = XName.Get(local, UnmodelledNamespace);
                continue;
            }

            if (!Modelled.Contains(local))
            {
                el.Name = Unmodelled(local, $"XamlFit does not model WinUI's {local} yet");
                continue;
            }

            if (WhyUnmodelled(el, local) is { } why)
            {
                el.Name = Unmodelled(local, why);
                continue;
            }

            if (local == "Grid") el.Attribute("RowSpacing")?.Remove();   // 垂直方向，跟寬度無關
        }

        // Spacing 與面板的內距最後換：要等子元素的名字都定了，才分得出誰是子元素、誰是屬性元素
        foreach (var panel in root.DescendantsAndSelf().Where(e => e.Name == wpf + "StackPanel").ToList())
            Spacing(panel);
        foreach (var grid in root.DescendantsAndSelf().Where(e => e.Name == wpf + "Grid").ToList())
            ColumnSpacing(grid, columnsFromSetters);
        foreach (var panel in root.DescendantsAndSelf().Where(e => e.Name == wpf + "Grid" || e.Name == wpf + "StackPanel").ToList())
            WrapInsets(panel);

        return true;
    }

    /// <summary>
    /// <c>x:Uid</c>：這個元素的文字屬性換成資源鍵「Uid.屬性」（<c>{loc:Uid …}</c>，掃描器認得的本地化標記延伸寫法）。
    /// <c>/Other/Key</c> 這種指到別的 .resw 的寫法、或鍵裡有別的字元 → 這個元素搬進「沒建模」：字從哪一份來這裡不讀。
    /// </summary>
    private static void Uid(XElement el, string uid, string? scope)
    {
        if (XamlScanner.TextPropertyOf(el.Name.LocalName) is not { } property) return;
        if (uid.Length == 0 || !uid.All(c => char.IsLetterOrDigit(c) || c is '_' or '.'))
        {
            el.Name = Unmodelled(el.Name.LocalName, "its text comes from x:Uid \"" + uid + "\" in a .resw this tool cannot locate");
            return;
        }
        var key = uid + "." + property;
        el.SetAttributeValue(property, "{loc:Uid " + (scope is null ? key : scope + XamlScanner.UidScopeSeparator + key) + "}");
    }

    private static XName Unmodelled(string local, string why) =>
        XName.Get(local, UnmodelledNamespace + "?" + Uri.EscapeDataString(why));

    /// <summary><see cref="UnmodelledNamespace"/> 帶的原因（一律以 "WinUI: " 開頭）；不是那個命名空間就是 null。</summary>
    public static string? UnmodelledReason(string ns)
    {
        if (!ns.StartsWith(UnmodelledNamespace, StringComparison.Ordinal)) return null;
        var q = ns.IndexOf('?');
        return ReasonPrefix + (q < 0 ? "XamlFit does not model this element yet" : Uri.UnescapeDataString(ns[(q + 1)..]));
    }

    private static string? WhyUnmodelled(XElement el, string local)
    {
        foreach (var (element, attribute) in UnmodelledSettings)
        {
            if (element != local || el.Attribute(attribute) is not { } a) continue;
            if (double.TryParse(a.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v == 0) continue;
            return $"WinUI's {local}.{attribute} is not modelled";
        }

        // 會讓字變寬或變窄、而這支沒量過的 TextBlock 設定
        if (local == "TextBlock" && el.Attribute("OpticalMarginAlignment") is { } oma
            && !oma.Value.Trim().Equals("None", StringComparison.OrdinalIgnoreCase))
            return "WinUI's TextBlock.OpticalMarginAlignment is not modelled";

        if (local == "StackPanel" && el.Attribute("Spacing") is { } spacing && IsHorizontal(el)
            && !double.TryParse(spacing.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return "its Spacing is not a literal number";

        if (local == "Grid" && el.Attribute("ColumnSpacing") is { } columnSpacing && ColumnCount(el) >= 2
            && !double.TryParse(columnSpacing.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return "its ColumnSpacing is not a literal number";

        foreach (var inset in PanelInsets)
            if (local is "Grid" or "StackPanel" && el.Attribute(inset) is { } a && AvaloniaRewrite.ParseThickness(a.Value) is null)
                return $"its {inset} is not a literal thickness";

        return null;
    }

    /// <summary><c>{x:Bind …}</c> → <c>{Binding …}</c>；<c>{ThemeResource X}</c> → <c>{DynamicResource X}</c>。</summary>
    private static void MarkupExtensions(XAttribute a)
    {
        var v = a.Value.TrimStart();
        if (!v.StartsWith('{')) return;
        if (v.StartsWith("{x:Bind", StringComparison.Ordinal)) a.Value = "{Binding" + v["{x:Bind".Length..];
        else if (v.StartsWith("{ThemeResource", StringComparison.Ordinal)) a.Value = "{DynamicResource" + v["{ThemeResource".Length..];
    }

    private static bool IsHorizontal(XElement panel) =>
        string.Equals((string?)panel.Attribute("Orientation"), "Horizontal", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<XElement> Children(XElement panel) =>
        panel.Elements().Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal));

    /// <summary>水平 StackPanel 的 Spacing → 第二個起每個子元素的左邊距（同 <see cref="AvaloniaRewrite"/>）。</summary>
    private static void Spacing(XElement panel)
    {
        // 「沒寫」也留記號：WidthResolver 靠有沒有記號分辨這是 WinUI 的面板（要去看樣式有沒有設 Spacing）還是別的方言的
        if (panel.Attribute("Spacing") is not { } a) { panel.SetAttributeValue(XName.Get("Spacing", ConsumedNamespace), NotWritten); return; }
        a.Remove();
        if (!IsHorizontal(panel))
        {
            // 垂直的 Spacing 跟寬度無關；但 Orientation 可能是樣式設的，留記號讓 WidthResolver 知道這裡丟掉了一個 Spacing
            if (!double.TryParse(a.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var g) || g != 0)
                panel.SetAttributeValue(XName.Get("Spacing", ConsumedNamespace), Dropped);
            return;
        }
        panel.SetAttributeValue(XName.Get("Spacing", ConsumedNamespace), Applied);
        if (!double.TryParse(a.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var gap) || gap == 0) return;

        var margins = new List<(XElement Child, double[] Margin)>();
        foreach (var child in Children(panel).Skip(1))
        {
            if (AvaloniaRewrite.ParseThickness((string?)child.Attribute("Margin") ?? "0") is not { } m)
            {
                panel.Name = Unmodelled("StackPanel", "its Spacing applies to a child whose Margin is not a literal");
                return;
            }
            margins.Add((child, m));
        }
        foreach (var (child, m) in margins)
            child.SetAttributeValue("Margin", string.Join(",", new[] { m[0] + gap, m[1], m[2], m[3] }.Select(v => v.ToString(CultureInfo.InvariantCulture))));
    }

    /// <summary>
    /// Grid 的 <c>ColumnSpacing</c> → 欄與欄之間插一欄固定寬（WPF 的 Grid 沒有 ColumnSpacing）。
    /// 子元素的欄號 c → 2c、跨 k 欄 → 2k−1：超出範圍的欄號與跨欄 WinUI 夾到最後一欄，換過之後 WPF 也夾到同一欄
    /// （WinUiOracle「columnspacing … past end」）。少於兩欄的 Grid 沒有欄間距可言。
    /// 欄號讀不出數字、或這份檔裡有 Setter 設 Grid.Column → 這個 Grid 搬進「沒建模」（子元素實際在哪一欄改寫時不知道）。
    /// </summary>
    private static void ColumnSpacing(XElement grid, bool columnsFromSetters)
    {
        if (grid.Attribute("ColumnSpacing") is not { } a) { grid.SetAttributeValue(XName.Get("ColumnSpacing", ConsumedNamespace), NotWritten); return; }
        a.Remove();
        grid.SetAttributeValue(XName.Get("ColumnSpacing", ConsumedNamespace), Applied);
        if (!double.TryParse(a.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var gap) || gap == 0) return;

        XNamespace wpf = WpfNamespace;
        var columns = grid.Element(wpf + "Grid.ColumnDefinitions")?.Elements(wpf + "ColumnDefinition").ToList() ?? [];
        if (columns.Count < 2) return;

        if (columnsFromSetters)
        {
            grid.Name = Unmodelled("Grid", "its ColumnSpacing needs each child's column, and a Setter in this file sets Grid.Column");
            return;
        }

        var placed = new List<(XElement Child, int Column, int Span)>();
        foreach (var child in Children(grid))
        {
            if (Index(child, "Grid.Column", 0) is not { } column || column < 0
                || Index(child, "Grid.ColumnSpan", 1) is not { } span || span < 1)
            {
                grid.Name = Unmodelled("Grid", "its ColumnSpacing applies to a child whose Grid.Column or Grid.ColumnSpan is not a literal");
                return;
            }
            placed.Add((child, column, span));
        }

        var width = gap.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < columns.Count - 1; i++)
            columns[i].AddAfterSelf(new XElement(wpf + "ColumnDefinition", new XAttribute("Width", width)));
        foreach (var (child, column, span) in placed)
        {
            if (column != 0) child.SetAttributeValue("Grid.Column", (2 * column).ToString(CultureInfo.InvariantCulture));
            if (span != 1) child.SetAttributeValue("Grid.ColumnSpan", (2 * span - 1).ToString(CultureInfo.InvariantCulture));
        }
    }

    private static int ColumnCount(XElement grid) =>
        grid.Elements().FirstOrDefault(e => e.Name.LocalName == "Grid.ColumnDefinitions")?.Elements().Count(e => e.Name.LocalName == "ColumnDefinition") ?? 0;

    private static int? Index(XElement child, string attribute, int fallback) =>
        child.Attribute(attribute) is not { } a ? fallback
        : int.TryParse(a.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>
    /// WinUI 的 Grid／StackPanel 自己有 Padding 與 BorderThickness，WPF 的沒有 → 外面包一層 Border 帶著它們，
    /// 決定這一塊在父層怎麼擺的屬性一起搬上去（不搬的話 Border 會撐滿、面板的 Width 卻還在裡面）。
    /// </summary>
    private static void WrapInsets(XElement panel)
    {
        var insets = PanelInsets.Select(n => panel.Attribute(n)).OfType<XAttribute>().ToList();
        if (insets.Count == 0) return;
        if (insets.All(a => AvaloniaRewrite.ParseThickness(a.Value) is { } t && t.All(v => v == 0)))
        {
            foreach (var a in insets) a.Remove();
            return;
        }

        var border = new XElement(XName.Get("Border", WpfNamespace));
        foreach (var a in insets) { border.SetAttributeValue(a.Name, a.Value); a.Remove(); }
        foreach (var name in OuterLayout)
            if (panel.Attribute(name) is { } a) { border.SetAttributeValue(a.Name, a.Value); a.Remove(); }

        if (panel.Parent is null)
        {
            // 根元素不能換：Border 當根、面板放進去
            var doc = panel.Document!;
            panel.Remove();
            border.Add(panel);
            doc.Add(border);
            return;
        }
        panel.ReplaceWith(border);
        border.Add(panel);
    }
}
