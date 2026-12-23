// --layout <out>：同一段 WinUI XAML 交給真的 WinUI 3 視窗與 XamlFit 的解析器，逐案比對（跟 AvaloniaOracle --layout 同一個判定）：
//   exact    兩邊差距 ≤ 0.5
//   safe     XamlFit 比較小（保守）
//   OVER     XamlFit 比 WinUI 大 —— 最嚴重的失敗（把裝不下說成裝得下）
//   open     WinUI 用無限寬量它，XamlFit 也說沒有上界
//   blocked  XamlFit 說量不到，而這一案本來就該量不到
// XamlFit 那邊走正式的路：WinUiRewrite → StyleIndex → ElementMeasurer → WidthResolver，內距表是內嵌的 winui-chrome.json。
// 字型度量由 XF_METRICS 指定（xamlfit fonts export --family "Segoe UI"，放暫存區、不進 repo）。
// ⚠ 根是一個固定寬的 Border：WinUI 的 Window 在 XAML 裡沒有 Width。
// ⚠ WinUI 那邊整棵樹關掉 UseLayoutRounding 再排（這台機器 125%），比的是不捨入的模型；捨入差不到一個裝置像素（XamlFit 坑 195）。
using System.Globalization;
using System.Text;
using System.Xml.Linq;
#if UWP_ORACLE
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
#endif
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;

#if UWP_ORACLE
namespace UwpOracle;
#else
namespace WinUiOracle;
#endif

internal static partial class Oracle
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private const string Long = "The quick brown fox jumps over the lazy dog and keeps running far beyond the edge of anything";

    private enum Want { Bound, Open, Blocked }

    private sealed record Case(string Name, string Body, Want Want = Want.Bound, int Width = 400);

    private static string P(string extra = "") => $"<TextBlock x:Name=\"probe\" Text=\"{Long}\" {extra}/>";

    private static string AutoStar(string first, string probeExtra = "") =>
        $"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"Auto\"/><ColumnDefinition/></Grid.ColumnDefinitions>{first}{P("Grid.Column=\"1\" " + probeExtra)}</Grid>";

    private static IEnumerable<Case> Cases() =>
    [
        new("root", P()),
        new("probe margin", P("Margin=\"5,0,7,0\"")),
        new("probe maxwidth", P("MaxWidth=\"150\"")),
        new("probe padding", P("Padding=\"6,0,4,0\"")),
        new("left aligned", P("HorizontalAlignment=\"Left\"")),
        new("border padding+thickness", $"<Border Width=\"300\" Padding=\"10\" BorderThickness=\"2\" HorizontalAlignment=\"Left\">{P()}</Border>"),
        new("grid 100,*", $"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions><TextBlock Text=\"x\"/>{P("Grid.Column=\"1\"")}</Grid>"),
        new("grid auto sibling text", AutoStar("<TextBlock Text=\"Display name:\"/>")),
        new("grid auto sibling semibold 20", AutoStar("<TextBlock Text=\"Workspace folder\" FontWeight=\"SemiBold\" FontSize=\"20\"/>")),
        new("grid span", $"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.ColumnSpan=\"2\"")}</Grid>"),
        new("grid padding", $"<Grid Padding=\"12,0,20,0\">{P()}</Grid>"),
        new("grid borderthickness", $"<Grid BorderThickness=\"3,0,5,0\" BorderBrush=\"Red\">{P()}</Grid>"),
        new("grid padding width left", $"<Grid Width=\"250\" Padding=\"10\" HorizontalAlignment=\"Left\">{P()}</Grid>"),
        new("grid padding in column", $"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"150\"/><ColumnDefinition/></Grid.ColumnDefinitions><Grid Grid.Column=\"1\" Padding=\"8\">{P()}</Grid></Grid>"),
        new("stackpanel padding", $"<StackPanel Padding=\"16,0\">{P()}</StackPanel>"),
        new("grid columnspacing", $"<Grid ColumnSpacing=\"10\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.Column=\"1\"")}</Grid>"),
        // ColumnSpacing 換成欄與欄之間的固定欄：欄號 c → 2c、跨 k 欄 → 2k−1（超出範圍兩邊都夾到最後一欄）
        new("columnspacing 3 cols middle", $"<Grid ColumnSpacing=\"12\"><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions><TextBlock Text=\"a\"/>{P("Grid.Column=\"1\"")}</Grid>"),
        new("columnspacing span 2", $"<Grid ColumnSpacing=\"12\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"80\"/><ColumnDefinition Width=\"90\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.ColumnSpan=\"2\"")}</Grid>"),
        new("columnspacing column past end", $"<Grid ColumnSpacing=\"20\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.Column=\"5\"")}</Grid>"),
        new("columnspacing span past end", $"<Grid ColumnSpacing=\"20\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition Width=\"50\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.Column=\"1\" Grid.ColumnSpan=\"9\"")}</Grid>"),
        new("columnspacing auto sibling", $"<Grid ColumnSpacing=\"16\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"Auto\"/><ColumnDefinition/></Grid.ColumnDefinitions><TextBlock Text=\"Display name:\"/>{P("Grid.Column=\"1\"")}</Grid>"),
        // 樣式設的 Spacing／ColumnSpacing：改寫看不到樣式，WidthResolver 看得到 → 量不到（當成 0 就是多給字空間）
        new("hstack spacing from style", $"<Grid><Grid.Resources><Style TargetType=\"StackPanel\"><Setter Property=\"Spacing\" Value=\"20\"/></Style></Grid.Resources><StackPanel Orientation=\"Horizontal\"><TextBlock Text=\"Name\"/>{P()}</StackPanel></Grid>", Want.Blocked),
        new("stack horizontal by style", $"<Grid><Grid.Resources><Style TargetType=\"StackPanel\"><Setter Property=\"Orientation\" Value=\"Horizontal\"/></Style></Grid.Resources><StackPanel Spacing=\"20\"><TextBlock Text=\"Name\"/>{P()}</StackPanel></Grid>", Want.Blocked),
        new("columnspacing from style", $"<Grid><Grid.Resources><Style TargetType=\"Grid\"><Setter Property=\"ColumnSpacing\" Value=\"24\"/></Style></Grid.Resources><Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.Column=\"1\"")}</Grid></Grid>", Want.Blocked),
        // 坑 211：文字自己有 Width，上面又有擋路者 —— 以前照 Width 算（360），WinUI 被外層裁到 343（高估）
        new("own width under style spacing", $"<Grid><Grid.Resources><Style TargetType=\"StackPanel\"><Setter Property=\"Spacing\" Value=\"20\"/></Style></Grid.Resources><StackPanel Orientation=\"Horizontal\"><TextBlock Text=\"Name\"/>{P("Width=\"360\"")}</StackPanel></Grid>", Want.Blocked),
        new("own width beside an auto sibling", AutoStar("<TextBlock Text=\"{Binding Label}\"/>", "Width=\"360\""), Want.Blocked),
        new("columnspacing from style, one column", $"<Grid><Grid.Resources><Style TargetType=\"Grid\"><Setter Property=\"ColumnSpacing\" Value=\"24\"/></Style></Grid.Resources><Grid>{P()}</Grid></Grid>"),
        new("columnspacing one column", $"<Grid ColumnSpacing=\"30\">{P()}</Grid>"),
        new("columnspacing bound", $"<Grid ColumnSpacing=\"{{Binding Gap}}\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.Column=\"1\"")}</Grid>", Want.Blocked),
        new("columnspacing style moves child", $"<Grid ColumnSpacing=\"10\"><Grid.Resources><Style TargetType=\"TextBlock\"><Setter Property=\"Grid.Column\" Value=\"1\"/></Style></Grid.Resources><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P()}</Grid>", Want.Blocked),
        new("grid rowspacing", $"<Grid RowSpacing=\"10\">{P()}</Grid>"),
        new("hstack sibling button", $"<StackPanel Orientation=\"Horizontal\"><Button Content=\"Cancel\"/>{P()}</StackPanel>"),
        new("hstack spacing 8 width", $"<StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><TextBlock Text=\"Name\"/><TextBlock Text=\"Value\"/>{P("Width=\"300\"")}</StackPanel>"),
        new("hstack spacing + margins", $"<StackPanel Orientation=\"Horizontal\" Spacing=\"12\"><Button Content=\"OK\" Margin=\"4\"/>{P("Margin=\"3,0,0,0\" Width=\"300\"")}</StackPanel>"),
        new("vstack spacing", $"<StackPanel Spacing=\"20\"><TextBlock Text=\"a\"/>{P()}</StackPanel>"),
        new("auto sibling checkbox", AutoStar("<CheckBox Content=\"On\"/>")),
        // 跟 Avalonia 那支一樣：Auto 欄裡的 HyperlinkButton／DropDownButton 自己多寬，量寬的那一段還沒教它（保守，不是 OVER）
        new("auto sibling hyperlink", AutoStar("<HyperlinkButton Content=\"Learn more\"/>"), Want.Blocked),
        new("auto sibling button", AutoStar("<Button Content=\"Browse…\"/>")),
        new("auto sibling dropdown", AutoStar("<DropDownButton Content=\"More\"/>"), Want.Blocked),
        new("auto sibling textbox 100", AutoStar("<TextBox Width=\"100\"/>")),
        new("button 200", $"<Button Width=\"200\">{P()}</Button>"),
        new("button padding 0", $"<Button Width=\"200\" Padding=\"0\">{P()}</Button>"),
        new("button stretch content", $"<Button Width=\"200\" HorizontalContentAlignment=\"Stretch\">{P()}</Button>"),
        new("togglebutton 200", $"<ToggleButton Width=\"200\">{P()}</ToggleButton>"),
        new("repeatbutton 200", $"<RepeatButton Width=\"200\">{P()}</RepeatButton>"),
        new("hyperlinkbutton 200", $"<HyperlinkButton Width=\"200\">{P()}</HyperlinkButton>"),
        new("checkbox 200", $"<CheckBox Width=\"200\">{P()}</CheckBox>"),
        new("checkbox 200 padding 20", $"<CheckBox Width=\"200\" Padding=\"20,0,0,0\">{P()}</CheckBox>"),
        new("radiobutton 200", $"<RadioButton Width=\"200\">{P()}</RadioButton>"),
        new("dropdownbutton 200", $"<DropDownButton Width=\"200\">{P()}</DropDownButton>"),
        new("splitbutton 200", $"<SplitButton Width=\"200\">{P()}</SplitButton>"),
        new("contentcontrol 200 padding", $"<ContentControl Width=\"200\" Padding=\"10\">{P()}</ContentControl>"),
        new("border in button stretch", $"<Button Width=\"250\" HorizontalContentAlignment=\"Stretch\"><Border Padding=\"5\">{P()}</Border></Button>"),
        new("scrollviewer default", $"<ScrollViewer>{P()}</ScrollViewer>"),
        new("scrollviewer tall", $"<ScrollViewer Height=\"100\"><StackPanel><Border Height=\"500\"/>{P()}</StackPanel></ScrollViewer>"),
        new("scrollviewer horizontal auto", $"<ScrollViewer HorizontalScrollBarVisibility=\"Auto\" HorizontalScrollMode=\"Enabled\">{P()}</ScrollViewer>", Want.Open),
        new("hstack alone", $"<StackPanel Orientation=\"Horizontal\">{P()}</StackPanel>"),
        new("canvas", $"<Canvas>{P()}</Canvas>", Want.Open),
        new("relativepanel", $"<RelativePanel>{P()}</RelativePanel>", Want.Blocked),
        new("viewbox", $"<Viewbox>{P()}</Viewbox>", Want.Blocked),
        new("auto sibling characterspacing", AutoStar("<TextBlock Text=\"Spaced\" CharacterSpacing=\"200\"/>"), Want.Blocked),
        new("auto sibling runs", AutoStar("<TextBlock><Run Text=\"Total:\"/><Run Text=\"12\"/></TextBlock>")),
        new("auto sibling bold span", AutoStar("<TextBlock><Bold>Total</Bold> 12</TextBlock>"), Want.Blocked),
        new("auto sibling x:Bind", AutoStar("<TextBlock Text=\"{x:Bind Title}\"/>"), Want.Blocked),
        new("auto sibling fontsize 28", AutoStar("<TextBlock Text=\"Heading\" FontSize=\"28\"/>")),
        new("auto sibling system style", AutoStar("<TextBlock Text=\"Heading\" Style=\"{StaticResource SubtitleTextBlockStyle}\"/>"), Want.Blocked),
        new("auto sibling fonticon", AutoStar("<FontIcon Glyph=\"&#xE713;\"/>"), Want.Blocked),
        new("collapsed sibling", AutoStar("<Button Content=\"Gone\" Visibility=\"Collapsed\"/>")),
        // 關起來的 ComboBox：選中項目的內容畫在框裡的 ContentPresenter 上，ComboBoxItem 自己的內距不在場（坑 22 的 WinUI 版）
        new("combobox 200", $"<ComboBox Width=\"200\" SelectedIndex=\"0\"><ComboBoxItem>{P()}</ComboBoxItem></ComboBox>"),
        new("combobox no width", $"<ComboBox SelectedIndex=\"0\"><ComboBoxItem>{P()}</ComboBoxItem></ComboBox>"),
        new("combobox padding 0", $"<ComboBox Width=\"200\" Padding=\"0\" SelectedIndex=\"0\"><ComboBoxItem>{P()}</ComboBoxItem></ComboBox>"),
        new("combobox padding 30", $"<ComboBox Width=\"200\" Padding=\"30,0,0,0\" SelectedIndex=\"0\"><ComboBoxItem>{P()}</ComboBoxItem></ComboBox>"),
        new("combobox stretch content", $"<ComboBox Width=\"200\" HorizontalContentAlignment=\"Stretch\" SelectedIndex=\"0\"><ComboBoxItem>{P()}</ComboBoxItem></ComboBox>"),
        new("combobox item padding", $"<ComboBox Width=\"200\" SelectedIndex=\"0\"><ComboBoxItem Padding=\"40,0,0,0\">{P()}</ComboBoxItem></ComboBox>"),
        new("combobox in column", $"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"150\"/><ColumnDefinition/></Grid.ColumnDefinitions><ComboBox Grid.Column=\"1\" SelectedIndex=\"0\"><ComboBoxItem>{P()}</ComboBoxItem></ComboBox></Grid>"),
        new("combobox stretch in column", $"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"150\"/><ColumnDefinition/></Grid.ColumnDefinitions><ComboBox Grid.Column=\"1\" HorizontalAlignment=\"Stretch\" SelectedIndex=\"0\"><ComboBoxItem>{P()}</ComboBoxItem></ComboBox></Grid>"),
        // Auto 欄裡的 ComboBox 自己多寬：選中的那一個、最寬的那一個、還是 MinWidth —— 先看兩邊怎麼答
        new("auto sibling combobox", AutoStar("<ComboBox SelectedIndex=\"0\"><ComboBoxItem Content=\"Small\"/><ComboBoxItem Content=\"A much longer second choice\"/></ComboBox>"), Want.Blocked),
        new("textbox probe", "<TextBox x:Name=\"probe\" Width=\"250\" Text=\"Hello\"/>"),
    ];

    private static string LayoutCases()
    {
        var fonts = Fonts() ?? throw new InvalidOperationException("set XF_METRICS to a fonts export that has Segoe UI");
        var chrome = LayoutTable();
        var resolver = fonts.ForWinUi([1.0]);
        var sb = new StringBuilder();
        sb.AppendLine(I($"scale|{Scale}"));
        int exact = 0, safe = 0, over = 0, wrong = 0;
        foreach (var c in Cases())
        {
            var xaml = $"<Border {Ns} Width=\"{c.Width}\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Top\">{c.Body}</Border>";
            string winText;
            double win;
            try
            {
                var root = (Border)Load(xaml.Replace("{x:Bind", "{Binding", StringComparison.Ordinal));   // x:Bind 只有編譯器懂
                Show(root);
                Unrounded(root);
                var probe = (FrameworkElement?)root.FindName("probe") ?? throw new InvalidOperationException("no probe");
                winText = Visible(probe, root);
                win = winText == "inf" ? double.PositiveInfinity : double.Parse(winText, CultureInfo.InvariantCulture);
                Remove(root);
            }
            catch (Exception ex) { sb.AppendLine($"{c.Name}|WINUI FAILED {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}"); wrong++; continue; }

            AvailableWidth ours;
            try { ours = Resolve(xaml, chrome, resolver); }
            catch (Exception ex) { sb.AppendLine($"{c.Name}|XAMLFIT FAILED {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}"); wrong++; continue; }

            string verdict;
            if (ours.Status == WidthStatus.Known)
            {
                var diff = ours.Px - win;
                if (c.Want == Want.Open) { verdict = "WRONG: expected no bound"; wrong++; }
                else if (c.Want == Want.Blocked) { verdict = "WRONG: expected blocked"; wrong++; }
                else if (diff > 0.5) { verdict = I($"OVER by {diff:F2}  <<<<<<"); over++; }
                else if (diff >= -0.5) { verdict = "exact"; exact++; }
                else { verdict = I($"safe (under by {-diff:F2})"); safe++; }
            }
            else if (ours.Status == WidthStatus.NoDeclaredLimit)
            {
                if (c.Want == Want.Open) { verdict = "open"; exact++; }
                else { verdict = $"WRONG: says no bound ({ours.Reason})"; wrong++; }
            }
            else
            {
                if (c.Want == Want.Blocked) { verdict = $"blocked: {ours.Reason}"; exact++; }
                else { verdict = $"WRONG: blocked ({ours.Status}: {ours.Reason})"; wrong++; }
            }
            var oursText = ours.Status == WidthStatus.Known ? ours.Px.ToString("F2", CultureInfo.InvariantCulture)
                : ours.Status == WidthStatus.NoDeclaredLimit ? "(open)" : "(n/a)";
            sb.AppendLine(I($"{c.Name}|{winText}|{oursText}|{verdict}"));
        }
        sb.AppendLine(I($"summary|{exact} match, {safe} conservative, {over} OVER-ESTIMATES, {wrong} wrong"));
        return sb.ToString();
    }

    private static AvailableWidth Resolve(string xaml, ChromeTable chrome, FontResolver fonts)
    {
        var doc = XDocument.Parse(xaml, LoadOptions.PreserveWhitespace);
        WinUiRewrite.Rewrite(doc);
        doc.AddAnnotation(new SourceFile("oracle.xaml"));
        var styles = new StyleIndex();
        styles.Add(doc, "oracle.xaml");
        var measurer = new ElementMeasurer(fonts, styles, chrome, "Segoe UI", 14);
        var resolver = new WidthResolver(chrome, styles, measurer);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var probe = doc.Descendants().First(e => (string?)e.Attribute(x + "Name") == "probe");
        return resolver.Resolve(probe);
    }

    /// <summary>
    /// probe 看得見多寬：WinUI 量它時給的可用寬（靠左的 TextBlock 的 ActualWidth 會縮到字寬，看起來永遠放得下 —— XamlFit 坑 192 的 WinUI 版），
    /// 夾 Width／MaxWidth、扣 Padding，再跟會裁切的祖先取交集。可用寬是無限（水平 StackPanel、Canvas、可水平捲動）→ "inf"。
    /// TextBox 這種輸入框：可用寬就是它裡面那個放字的 ScrollViewer 的內容區。
    /// </summary>
    private static string Visible(FrameworkElement probe, FrameworkElement root)
    {
        if (probe is TextBox tb0)
        {
            var host = Visuals(tb0).OfType<FrameworkElement>().FirstOrDefault(e => e.Name == "ContentElement");
            var inner = host is null ? null : Visuals(host).OfType<ScrollContentPresenter>().FirstOrDefault();
            return inner is null ? "error-no-host" : inner.ActualWidth.ToString("0.###", CultureInfo.InvariantCulture);
        }
        // 跟 AvaloniaOracle 同一個量法：留給它的空間（無限寬就用它自己的寬），再讓會裁切的祖先（捲動區、根）取交集。
        var constraint = LayoutInformation.GetAvailableSize(probe).Width - probe.Margin.Left - probe.Margin.Right;
        constraint = Math.Min(constraint, Math.Min(probe.MaxWidth, double.IsNaN(probe.Width) ? double.PositiveInfinity : probe.Width));
        var pad = probe is TextBlock tb ? tb.Padding.Left + tb.Padding.Right : 0;
        constraint -= pad;
        var own = probe.ActualWidth - pad;
        double left = probe is TextBlock t3 ? t3.Padding.Left : 0;
        // ⚠ 跟 Avalonia 不同：WinUI 的 TextBlock 回報的寬度是整段字（比留給它的空間寬），超出的部分被版面裁掉 ——
        //   所以有限的時候看得見的就是留給它的空間，不取兩者大的（取大的會把整段字當成看得見，第一版量到 388 對 176）
        double right = left + (double.IsInfinity(constraint) ? own : constraint);
        bool clipped = false;
        for (var e = VisualTreeHelper.GetParent(probe) as FrameworkElement; e is not null; e = VisualTreeHelper.GetParent(e) as FrameworkElement)
        {
            if (!(e is ScrollContentPresenter || e == root)) continue;
            if (e is ScrollContentPresenter && double.IsInfinity(LayoutInformation.GetAvailableSize(e).Width)) return "inf";   // 可水平捲動
            var origin = probe.TransformToVisual(e).TransformPoint(new Windows.Foundation.Point(0, 0));
            left = Math.Max(left, -origin.X);
            right = Math.Min(right, e.ActualWidth - origin.X);
            clipped = true;
            if (e == root) break;
        }
        if (!clipped && double.IsInfinity(constraint)) return "inf";
        return Math.Max(0, right - left).ToString("0.###", CultureInfo.InvariantCulture);
    }
}
