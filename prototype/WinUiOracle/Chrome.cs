// --chrome-json：WinUI 預設主題下內建控制項的水平外框。跟 AvaloniaOracle 的 Generate.cs 同一個量法：
// 內容控制項放一個 100 寬的方塊、量控制項多寬；文字框類給 300 寬、量放字的那一層剩多寬。
// 明寫 Padding=0／BorderThickness=0 各量一次，看那一格是「取代」還是「沒用到」。不抄 generic.xaml（XamlA11y 坑 124）。
// ⚠ prototype/UwpOracle 也編這一份（UWP_ORACLE：Windows.UI.Xaml 是同一套 API）—— 兩邊用同一個量法，不另抄一份。
//   各自不同的只有表頭（主題名、說明、平台），在各自的 Oracle.cs（TableTheme／TableNote／TablePlatform）。
using System.Text;
using System.Text.Json;
#if UWP_ORACLE
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
using TextElementType = Windows.UI.Xaml.Documents.TextElement;

namespace UwpOracle;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using TextElementType = Microsoft.UI.Xaml.Documents.TextElement;

namespace WinUiOracle;
#endif

internal static partial class Oracle
{
    private const double W = 100;

    private static Border Box() => new() { Width = W, Height = 10 };

    private static double Sum(Thickness t) => t.Left + t.Right;

    /// <summary>⚠ 這台機器是 125%：排版捨入讓 Button 的外框量成 23.2（不是 Padding 22 ＋ Border 2）。
    /// 表要的是不捨入的值（100% 時兩者相同，其餘縮放差不到一個裝置像素 —— 跟 Avalonia 那份同一個取捨，XamlFit 坑 195）。
    /// 所以範本套上之後把整棵樹的 UseLayoutRounding 關掉再排一次。</summary>
    internal static void Unrounded(FrameworkElement c)
    {
        c.UseLayoutRounding = false;
        foreach (var e in Visuals(c).OfType<UIElement>()) { e.UseLayoutRounding = false; e.InvalidateMeasure(); }
        c.InvalidateMeasure();
        _canvas.UpdateLayout();
    }

    internal static bool Rounded;

    private static double Around(Func<Control> make, Action<Control>? tweak = null)
    {
        var c = make();
        tweak?.Invoke(c);
        Show(c);
        if (!Rounded) Unrounded(c);
        var width = c.ActualWidth - W;
        Remove(c);
        return width;
    }

    private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var g in Visuals(child)) yield return g;
        }
    }

    /// <summary>文字框類：控制項 300 寬，量名叫 <paramref name="part"/> 的範本零件裡放字的那一層剩多寬。</summary>
    private static double Hosted(Func<Control> make, string part)
    {
        var c = make();
        c.Width = 300;
        Show(c);
        if (!Rounded) Unrounded(c);
        var host = Visuals(c).OfType<FrameworkElement>().FirstOrDefault(e => e.Name == part);
        // ScrollViewer 的內容區（ScrollContentPresenter）才是字排進去的寬；沒有就用零件自己
        var inner = host is null ? null : Visuals(host).OfType<ScrollContentPresenter>().FirstOrDefault() as FrameworkElement ?? host;
        var width = inner is null ? double.NaN : 300 - inner.ActualWidth;
        Remove(c);
        return width;
    }

    /// <summary>
    /// ComboBox 300 寬、選中一個項目：關起來的框裡放選中內容的那個 ContentPresenter（範本零件名 ContentPresenter）剩多寬。
    /// ⚠ 那個 ContentPresenter 預設不拉伸（XamlFit 坑 21 的 WinUI 版），HorizontalContentAlignment 設成 Stretch 量到的才是可用區域。
    /// </summary>
    private static double ComboHosted(Action<Control>? tweak = null)
    {
        var c = new ComboBox { Width = 300, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        c.Items.Add(new ComboBoxItem { Content = Box() });
        c.SelectedIndex = 0;
        tweak?.Invoke(c);
        Show(c);
        if (!Rounded) Unrounded(c);
        var host = Visuals(c).OfType<ContentPresenter>().FirstOrDefault(e => e.Name == "ContentPresenter");
        var width = host is null ? double.NaN : 300 - host.ActualWidth;
        Remove(c);
        return width;
    }

    /// <summary>ScrollViewer 300 寬、內容 5000 高（捲軸一定在）：內容拿到的寬度少了多少。</summary>
    private static double ScrollBarTakes()
    {
        var inner = new Border { Height = 5000 };
        var sv = new ScrollViewer { Width = 300, Height = 200, Content = inner };
        Show(sv);
        if (!Rounded) Unrounded(sv);
        var w = 300 - inner.ActualWidth;
        Remove(sv);
        return w;
    }

    /// <summary>不是 Control 的 FrameworkElement 與行內文字元素（反射，不是手列）。</summary>
    private static IEnumerable<string> NoTemplate() =>
        typeof(Button).Assembly.GetExportedTypes()
            .Where(t => !t.IsAbstract && t.IsPublic
                        && (t.Namespace == XamlNs + ".Controls" || t.Namespace == XamlNs + ".Shapes" || t.Namespace == XamlNs + ".Documents")
                        && ((typeof(FrameworkElement).IsAssignableFrom(t) && !typeof(Control).IsAssignableFrom(t))
                            || typeof(TextElementType).IsAssignableFrom(t)))
            .Select(t => t.Name).Distinct().Order(StringComparer.Ordinal);

    /// <summary>Microsoft.UI.Xaml 或 Windows.UI.Xaml。</summary>
    private static readonly string XamlNs = typeof(UIElement).Namespace!;

    private static string ChromeJson()
    {
        var rows = new List<(string Name, double Chrome, double? Pad, double? Border, string? PadMode, string? BorderMode, double MinWidth, string? Note)>();

        void Content(string name, Func<Control> make, string? note = null)
        {
            var probe = Show(make());
            var pad = Sum(probe.Padding);
            var border = Sum(probe.BorderThickness);
            var min = probe.MinWidth;
            Remove(probe);
            var chrome = Around(make);
            var noPad = Around(make, c => c.Padding = new Thickness(0));
            var noBorder = Around(make, c => c.BorderThickness = new Thickness(0));
            string? Mode(double without, double dflt) =>
                Math.Abs(chrome - without - dflt) < 0.01 ? "replace" : Math.Abs(chrome - without) < 0.01 ? "ignore" : null;
            rows.Add((name, chrome, pad, border, pad == 0 ? null : Mode(noPad, pad), border == 0 ? null : Mode(noBorder, border), min, note));
        }

        void Host(string name, Func<Control> make, string part, string note)
        {
            var probe = Show(make());
            var pad = Sum(probe.Padding);
            var border = Sum(probe.BorderThickness);
            var min = probe.MinWidth;
            Remove(probe);
            rows.Add((name, Hosted(make, part), pad, border, null, null, min, note));
        }

        Content("Button", () => new Button { Content = Box() });
        Content("ToggleButton", () => new ToggleButton { Content = Box() });
        Content("RepeatButton", () => new RepeatButton { Content = Box() });
        Content("HyperlinkButton", () => new HyperlinkButton { Content = Box() });
        Content("CheckBox", () => new CheckBox { Content = Box() });
        Content("RadioButton", () => new RadioButton { Content = Box() });
        Content("ContentControl", () => new ContentControl { Content = Box() });
        Content("UserControl", () => new UserControl { Content = Box() });
        Content("ListViewItem", () => new ListViewItem { Content = Box() });
        Content("GridViewItem", () => new GridViewItem { Content = Box() });
        Content("ListBoxItem", () => new ListBoxItem { Content = Box() });
        Content("ComboBoxItem", () => new ComboBoxItem { Content = Box() });
        Content("DropDownButton", () => new DropDownButton { Content = Box() }, "includes the chevron");
        Content("SplitButton", () => new SplitButton { Content = Box() }, "includes the secondary (chevron) button");
        Content("ToggleSplitButton", () => new ToggleSplitButton { Content = Box() }, "includes the secondary (chevron) button");
        {
            var probe = Show(new ComboBox());
            var pad = Sum(probe.Padding);
            var border = Sum(probe.BorderThickness);
            var min = probe.MinWidth;
            Remove(probe);
            var chrome = ComboHosted();
            var noPad = ComboHosted(c => c.Padding = new Thickness(0));
            var noBorder = ComboHosted(c => c.BorderThickness = new Thickness(0));
            string? Mode(double without, double dflt) =>
                Math.Abs(chrome - without - dflt) < 0.01 ? "replace" : Math.Abs(chrome - without) < 0.01 ? "ignore" : null;
            rows.Add(("ComboBox", chrome, pad, border, pad == 0 ? null : Mode(noPad, pad), border == 0 ? null : Mode(noBorder, border), min,
                "measured via the ContentPresenter that shows the selected item (content width does not propagate); includes the drop-down glyph column"));
        }
        Host("TextBox", () => new TextBox(), "ContentElement", "measured via the ScrollViewer the text is laid out in (content width does not propagate)");
        Host("PasswordBox", () => new PasswordBox(), "ContentElement", "measured via the ScrollViewer the text is laid out in");

        var sb = new StringBuilder();
        sb.Append("{\n  \"schemaVersion\": 2,\n");
        sb.Append($"  \"generatedOn\": \"{DateTime.UtcNow:yyyy-MM-dd}\",\n");
        sb.Append($"  \"theme\": {JsonSerializer.Serialize(TableTheme())},\n");
        sb.Append($"  \"dotnet\": \"{Environment.Version}\",\n");
        sb.Append(I($"  \"rasterizationScale\": {Scale},\n"));
        sb.Append($"  \"note\": {JsonSerializer.Serialize(TableNote)},\n");
        sb.Append($"  \"platform\": \"{TablePlatform}\",\n");
        var scrollBar = ScrollBarTakes();
        sb.Append(I($"  \"scrollBarWidth\": {scrollBar},\n"));
        var overlay = scrollBar == 0 ? $" {TablePlatform} scroll bars overlay the content." : "";
        sb.Append($"  \"scrollBarWidthNote\": \"ScrollViewer 300 wide with content 5000 tall: 300 minus the width its content gets.{overlay}\",\n");
        sb.Append("  \"windowFrame\": 0,\n  \"windowFrameThreeD\": 0,\n");
        sb.Append($"  \"windowFrameNote\": \"A {TablePlatform} window has no Width in XAML (its size comes from code), so a window never bounds text here.\",\n");
        sb.Append("  \"noTemplate\": [" + string.Join(", ", NoTemplate().Select(n => "\"" + n + "\"")) + "],\n");
        sb.Append("  \"noTemplateNote\": \"FrameworkElements that are not Controls, and inline text elements (checked by reflection), so they add no chrome of their own.\",\n");
        sb.Append("  \"controls\": {\n");
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var parts = new List<string> { I($"\"chromeWidth\": {Math.Round(r.Chrome, 3)}") };
            if (r.Pad is { } p) parts.Add(I($"\"padding\": {p}"));
            if (r.Border is { } b) parts.Add(I($"\"border\": {b}"));
            if (r.PadMode is { } pm) parts.Add($"\"paddingMode\": \"{pm}\"");
            if (r.BorderMode is { } bm) parts.Add($"\"borderMode\": \"{bm}\"");
            if (r.MinWidth > 0) parts.Add(I($"\"minWidth\": {r.MinWidth}"));
            if (r.Note is { } n) parts.Add($"\"note\": {JsonSerializer.Serialize(n)}");
            sb.Append($"    \"{r.Name}\": {{ {string.Join(", ", parts)} }},\n");
        }
        // ScrollViewer 自己沒有內距，只有捲軸：佔多少就是上面量到的那個
        sb.Append(I($"    \"ScrollViewer\": {{ \"chromeWidth\": {scrollBar}, \"padding\": 0, \"border\": 0, \"note\": \"see scrollBarWidth\" }}\n"));
        sb.Append("  }\n}\n");
        return sb.ToString();
    }
}
