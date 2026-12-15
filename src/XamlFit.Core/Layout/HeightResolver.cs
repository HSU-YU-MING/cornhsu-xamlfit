using System.Globalization;
using System.Xml.Linq;
using XamlFit.Core.Xaml;

namespace XamlFit.Core.Layout;

/// <summary>
/// 一個換行文字位置的**可用高度**，以及它是誰給的。
///
/// ⚠ 這是垂直那一側的**第一版**，刻意比 <see cref="WidthResolver"/> 小很多。每一個簡化都往
///   「可用高度算得比實際大」那邊錯 —— 也就是**少報**（憲法容忍漏看，不容忍謊報）。
///   反過來的每一個都會變成假警報，而假警報會讓人把閘門關掉（憲法第 4 條）。
/// </summary>
public sealed record HeightBound(double? Px, string Source, string Reason)
{
    /// <summary>路上先遇到會垂直捲動的祖先：內容捲得到，所以沒有上界（<see cref="Px"/> 是 null）。</summary>
    public bool Scrolls { get; init; }

    /// <summary>上界來自祖先（不是元素自己宣告的）—— 報告要說出來，不然使用者去那個元素上找 Height 會找不到。</summary>
    public bool FromAncestor { get; init; }

    /// <summary>路上有垂直 StackPanel：同一疊裡前面的兄弟也吃預算，而這一版沒有扣。只會少報。</summary>
    public bool ThroughVerticalStack { get; init; }

    /// <summary>給上界的那個元素有 Padding／BorderThickness，這一版沒有扣。只會少報。</summary>
    public bool IgnoredInsets { get; init; }

    public static readonly HeightBound None = new(null, "", "no declared height bound");

    public static HeightBound NotKnown(string reason) => new(null, "", reason);
}

/// <summary>
/// 從文字所在的元素往上走，找出**第一個**真的約束它的高度上界。
///
/// ⚠ **是最近的那一個，不是最緊的那一個** —— 這是拿真的 WPF 量出來的（`LayoutOracle --vertical`）：
///   固定 40 的 Grid 列裡放一個 <c>Border Height="200"</c>，裡面的文字 <c>ActualHeight</c> 是 **200**。
///   那顆 Border 自己溢出了那一列，但那是版面的事，不是「文字放不下它自己的框」。
///   取最緊的話，這一案會報出一筆螢幕上不存在的裁切 —— **假紅燈**。
///
/// ⚠ **可捲的祖先要在「它與上界之間」才算數**，不是「鏈上任何地方有一個」。同樣是量出來的：
///   <c>ScrollViewer</c> 裡面放固定 40 的列，那一列**還是 40**（視埠 300、ScrollableHeight 0），
///   文字照樣溢出去蓋到下一列。外面能捲不會讓裡面那一列變寬鬆。
/// </summary>
public sealed class HeightResolver(StyleIndex styles)
{
    private readonly StyleIndex _styles = styles;

    /// <summary>範本裡自帶 ScrollViewer、而且**垂直**方向會捲的清單控制項。</summary>
    /// <remarks>
    /// ⚠ 這幾個**一律**當成可捲，連明寫 <c>ScrollViewer.VerticalScrollBarVisibility="Disabled"</c> 也一樣 ——
    ///   實量過：<c>ListBox Height="40"</c> 加上 Disabled，項目裡那段文字的 <c>ActualHeight</c> 照樣是
    ///   121.92（不是 40）。清單的高度**從來不是**項目內文字的上界，它只決定看得到幾個項目。
    ///   ⚠ 這跟寬度那一側不一樣（那邊 Disabled 之後清單寬度就是硬上界），不要去「對齊」。
    /// </remarks>
    private static readonly string[] ScrollingLists = ["ListBox", "ListView", "TreeView", "DataGrid"];

    /// <summary>垂直方向給子元素無限高度的面板（所以子元素自己永遠不被量測約束）。</summary>
    private static readonly string[] InfiniteHeightPanels = ["StackPanel", "WrapPanel", "VirtualizingStackPanel"];

    public HeightBound Resolve(XElement host)
    {
        var throughStack = false;
        var fromAncestor = false;

        for (var cur = host; cur is not null; cur = cur.Parent)
        {
            var local = cur.Name.LocalName;

            // 屬性元素（<Grid.RowDefinitions>）不是版面上的一層
            if (local.Contains('.', StringComparison.Ordinal)) continue;

            // 1. 走到一份檔案的根：**不拿根自己的 Height 當上界**。
            //    視窗可以被拉大，宣告的 Height 是初始大小不是上界；而 UserControl／Page 的高度由放它的人決定。
            //    ⚠ 寬度那一側對同一件事的答案是「做成 opt-in 的 assumeWindowMinWidth，預設關」，
            //      這裡照那個先例。拿 Window Height 當上界的話，每一個長一點的說明文字都會變成 fail。
            if (IsRootKind(local)) return Done(HeightBound.None with { Reason = $"<{local}> is the root: its Height is the initial size, not a bound" });

            // 2. 走進範本／資源字典：高度由使用端決定
            if (IsTemplateBoundary(local))
                return Done(HeightBound.NotKnown($"inside <{local}>: the height is decided where this is used"));

            // 3. 可捲？排在「它自己的 Height」前面 —— ScrollViewer Height="40" 的意思是
            //    「視埠 40、內容想多高就多高」，不是「內容只有 40」。
            if (cur != host)
                switch (ScrollsVertically(cur))
                {
                    case (true, var why):
                        return Done(HeightBound.None with { Scrolls = true, Reason = why });
                    case (null, var why):
                        // 讀不出來 → 當成會捲（不報）。往漏看那邊錯。
                        return Done(HeightBound.NotKnown(why) with { Scrolls = true });
                }

            // 4. 這一層自己宣告的高度上界
            switch (HeightBoundOn(cur))
            {
                case (not null, var px):
                    return Done(new HeightBound(px, Describe(cur, local, fromAncestor), "declared height")
                    {
                        FromAncestor = fromAncestor,
                        IgnoredInsets = HasInsets(cur),
                    });
                case (null, _) when DeclaresUnreadableHeight(cur):
                    return Done(HeightBound.NotKnown($"<{local}> declares a Height this tool cannot read"));
            }

            // 5. 固定高度的 Grid 列（語料裡這一種最多）
            if (cur.Parent is { } parent && parent.Name.LocalName.EndsWith("Grid", StringComparison.Ordinal))
            {
                var row = FixedRowHeight(parent, cur);
                if (row.Px is { } rowPx)
                    return Done(new HeightBound(rowPx, row.Source, "fixed Grid row")
                    {
                        FromAncestor = true,
                        IgnoredInsets = HasInsets(parent),
                    });
                if (row.Stop is { } why)
                    return Done(HeightBound.NotKnown(why));
            }

            if (EndsWithAny(local, InfiniteHeightPanels) && !IsHorizontal(cur)) throughStack = true;
            fromAncestor = true;
        }

        return Done(HeightBound.None);

        HeightBound Done(HeightBound b) => throughStack ? b with { ThroughVerticalStack = true } : b;
    }

    private static string Describe(XElement el, string local, bool fromAncestor) =>
        fromAncestor ? $"<{local}>'s Height" : "its own Height";

    /// <summary>
    /// 這個元素會不會垂直捲動。(true, 原因) = 會；(null, 原因) = 讀不出來；(false, _) = 不會。
    ///
    /// ⚠ <c>ScrollViewer</c> 的 <c>VerticalScrollBarVisibility</c> **預設會捲**（實量：沒寫 → ScrollableHeight &gt; 0），
    ///   只有明寫 <c>Disabled</c> 才不捲；<c>Hidden</c> **照樣捲**（只是看不到捲軸）。
    ///   ⚠ 水平那一側剛好相反（預設 <c>Disabled</c>，要明寫 Auto／Visible 才算）——
    ///   <see cref="WidthResolver"/> 裡那一段不能照抄過來，抄了會把一整片可捲的位置報成裁切。
    /// </summary>
    private (bool? Scrolls, string Why) ScrollsVertically(XElement el)
    {
        var local = el.Name.LocalName;

        if (EndsWithAny(local, ScrollingLists))
            return (true, $"<{local}> scrolls vertically; its height limits how many items are visible, not how tall the text may be");

        if (!local.EndsWith("ScrollViewer", StringComparison.Ordinal))
        {
            // 任何元素都可以帶 ScrollViewer.VerticalScrollBarVisibility 給範本裡的 ScrollViewer
            var attached = _styles.ResolveEx(el, "ScrollViewer.VerticalScrollBarVisibility", inheritable: false);
            if (attached.IsValue && !IsOneOf(attached.Value, "Disabled"))
                return (true, $"<{local}> scrolls vertically (ScrollViewer.VerticalScrollBarVisibility)");
            return (false, "");
        }

        var v = _styles.ResolveEx(el, "VerticalScrollBarVisibility", inheritable: false);
        if (v.IsUnreadable)
            return (null, $"VerticalScrollBarVisibility of <{local}> is not statically readable");

        // 沒寫 = 會捲（預設值），所以只有明寫 Disabled 才不是
        return v.IsValue && IsOneOf(v.Value, "Disabled")
            ? (false, "")
            : (true, $"<{local}> scrolls vertically; text is not clipped by its height");
    }

    /// <summary>這個元素身上宣告的高度上界（Height 與 MaxHeight 取小的）。</summary>
    private (double? Px, double Value) HeightBoundOn(XElement el)
    {
        double? result = null;
        foreach (var property in (ReadOnlySpan<string>)["Height", "MaxHeight"])
        {
            var r = _styles.ResolveEx(el, property, inheritable: false);
            if (r.IsValue && WidthResolver.TryLength(r.Value, out var h) && (result is null || h < result))
                result = h;
        }
        return (result, result ?? 0);
    }

    private bool DeclaresUnreadableHeight(XElement el)
    {
        foreach (var property in (ReadOnlySpan<string>)["Height", "MaxHeight"])
        {
            var r = _styles.ResolveEx(el, property, inheritable: false);
            if (r.IsUnreadable) return true;
            // 寫了但不是長度（Auto、綁定解出來的非數字）：Auto 不是上界，其他的讀不懂
            if (r.IsValue && !WidthResolver.TryLength(r.Value, out _) && !IsOneOf(r.Value, "Auto")) return true;
        }
        return false;
    }

    /// <summary>
    /// 這個子元素所在的 Grid 列是不是固定高度。
    /// 回傳 Px = 可用高度（跨列的話是加總）；Stop = 不要再往上走的理由（算不出來）。
    /// </summary>
    /// <remarks>
    /// ⚠ <c>Auto</c> 列**不是上界**（它會長高），所以回 (null, null) = 繼續往上走。
    /// ⚠ <c>*</c> 列停下來、不往上走：往上會撿到 Grid 自己的 Height，而那是**整個** Grid 的高度，
    ///   拿它當一列的預算會把預算算得太大（漏看）。停在這裡至少說得出「算不出來」。
    /// </remarks>
    private (double? Px, string? Source, string? Stop) FixedRowHeight(XElement grid, XElement child)
    {
        var specs = ReadRows(grid);
        if (specs.Count == 0) return (null, null, null);   // 沒有 RowDefinitions = 只有一列，等於沒有列約束

        var (row, span) = RowOf(child);
        if (row < 0) return (null, null, "a non-numeric Grid.Row or Grid.RowSpan");

        row = Math.Min(row, specs.Count - 1);
        span = Math.Min(span, specs.Count - row);

        double total = 0;
        for (var i = row; i < row + span; i++)
        {
            switch (specs[i])
            {
                case (RowKind.Fixed, var px): total += px; break;
                case (RowKind.Auto, _): return (null, null, null);          // 會長高 → 不是上界，繼續往上
                case (RowKind.Star, _): return (null, null, $"row {i} of the Grid is a * row (its height is shared out at runtime)");
                default: return (null, null, $"row {i} of the Grid has a height this tool cannot read");
            }
        }

        var what = span > 1 ? $"Grid rows {row}–{row + span - 1}" : $"Grid row {row}";
        return (total, what, null);
    }

    private static (int Row, int Span) RowOf(XElement el)
    {
        var row = 0;
        if (el.Attribute("Grid.Row")?.Value is { } r
            && !int.TryParse(r, NumberStyles.Integer, CultureInfo.InvariantCulture, out row))
            return (-1, 1);

        var span = 1;
        if (el.Attribute("Grid.RowSpan")?.Value is { } s
            && !int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out span))
            return (-1, 1);

        return (Math.Max(0, row), Math.Max(1, span));
    }

    private enum RowKind { Fixed, Auto, Star, Unknown }

    /// <summary>讀列定義。支援屬性元素與 <c>RowDefinitions="Auto,*,100"</c> 簡寫（同欄那一側）。</summary>
    private List<(RowKind Kind, double Px)> ReadRows(XElement grid)
    {
        var result = new List<(RowKind, double)>();

        if (grid.Attribute("RowDefinitions")?.Value is { Length: > 0 } shorthand)
        {
            foreach (var part in shorthand.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                result.Add(ParseRow(part));
            return result;
        }

        var holder = grid.Elements().FirstOrDefault(e => e.Name.LocalName.EndsWith(".RowDefinitions", StringComparison.Ordinal));
        if (holder is null) return result;

        foreach (var rd in holder.Elements().Where(e => e.Name.LocalName == "RowDefinition"))
        {
            var heightR = _styles.AttributeValue(rd, "Height");
            var maxR = _styles.AttributeValue(rd, "MaxHeight");

            // ⚠ MinHeight 刻意不看：它只會把列撐大，而更大的預算只會讓這條規則少報。
            if (heightR.IsUnreadable || maxR.IsUnreadable || rd.Attribute("Style") is not null)
            {
                result.Add((RowKind.Unknown, 0));
                continue;
            }
            if (rd.Attribute("SharedSizeGroup") is not null)
            {
                // 列高由整個 scope 的其他 Grid 共同決定 —— 不猜（同欄那一側）
                result.Add((RowKind.Unknown, 0));
                continue;
            }

            // ⚠ Height 省略時預設是 "*"，不是 Auto 也不是 0（同欄那一側）
            var spec = ParseRow(heightR.IsValue ? heightR.Value : "*");

            // MaxHeight 可以把一個 Auto／* 列變成有上界的列
            if (spec.Kind != RowKind.Fixed && maxR.IsValue && WidthResolver.TryLength(maxR.Value, out var max))
                spec = (RowKind.Fixed, max);

            result.Add(spec);
        }

        return result;
    }

    private static (RowKind Kind, double Px) ParseRow(string raw)
    {
        var v = raw.Trim();
        if (v.Length == 0) return (RowKind.Unknown, 0);
        if (IsOneOf(v, "Auto")) return (RowKind.Auto, 0);
        if (v.EndsWith('*')) return (RowKind.Star, 0);
        return WidthResolver.TryLength(v, out var px) ? (RowKind.Fixed, px) : (RowKind.Unknown, 0);
    }

    private bool HasInsets(XElement el) =>
        _styles.ResolveEx(el, "Padding", inheritable: false).IsValue
        || _styles.ResolveEx(el, "BorderThickness", inheritable: false).IsValue;

    private bool IsHorizontal(XElement el)
    {
        var r = _styles.ResolveEx(el, "Orientation", inheritable: false);
        return r.IsValue && IsOneOf(r.Value, "Horizontal");
    }

    private static bool IsRootKind(string local) =>
        local is "Window" or "Page" or "UserControl" or "NavigationWindow"
        || local.EndsWith("Window", StringComparison.Ordinal);

    private static bool IsTemplateBoundary(string local) =>
        local is "ControlTemplate" or "DataTemplate" or "ItemsPanelTemplate" or "HierarchicalDataTemplate"
            or "ResourceDictionary" or "Style" or "Setter";

    private static bool EndsWithAny(string local, params string[] names)
    {
        foreach (var n in names)
            if (local.EndsWith(n, StringComparison.Ordinal)) return true;
        return false;
    }

    private static bool IsOneOf(string? value, params string[] options)
    {
        var v = value?.Trim();
        foreach (var o in options)
            if (string.Equals(v, o, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
