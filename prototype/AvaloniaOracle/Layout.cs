// --layout：同一段 Avalonia XAML 交給 Avalonia（headless＋Skia）與 XamlFit 的解析器，逐案比對。
// 跟 prototype/LayoutOracle 同一個判定：
//   exact    兩邊差距 ≤ 0.5
//   safe     XamlFit 比較小（保守）
//   OVER     XamlFit 比 Avalonia 大 —— 最嚴重的失敗（把裝不下說成裝得下），整支程式回 1
//   open     Avalonia 沒有裁切，XamlFit 也說沒有上界
//   blocked  XamlFit 說量不到，而這一案本來就該量不到
// XamlFit 那邊走正式的路：AvaloniaRewrite → StyleIndex → ElementMeasurer → WidthResolver，
// 內距表是內嵌的 avalonia-fluent-chrome.json、字型是內嵌的 Inter（縮放 1 進位）。
using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;
using FontMetrics = XamlFit.Core.Fonts.FontMetrics;

internal static class Layout
{
    private const string Ns = "xmlns=\"https://github.com/avaloniaui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private const string Long = "The quick brown fox jumps over the lazy dog and keeps running far beyond the edge of anything";

    private enum Want { Bound, Open, Blocked }

    private sealed record Case(string Name, string Body, Want Want = Want.Bound, string Window = "Width=\"400\" Height=\"300\"");

    private static string P(string extra = "") => $"<TextBlock x:Name=\"probe\" Text=\"{Long}\" {extra}/>";

    private static IEnumerable<Case> Cases() =>
    [
        new("window", P()),
        new("window padding", P(), Window: "Width=\"400\" Height=\"300\" Padding=\"10,0,30,0\""),
        new("probe margin", P("Margin=\"5,0,7,0\"")),
        new("probe maxwidth", P("MaxWidth=\"150\"")),
        new("probe padding", P("Padding=\"6,0,4,0\"")),
        new("left aligned", P("HorizontalAlignment=\"Left\"")),
        new("border padding+thickness", $"<Border Width=\"300\" Padding=\"10\" BorderThickness=\"2\" HorizontalAlignment=\"Left\">{P()}</Border>"),
        new("panel", $"<Panel>{P()}</Panel>"),
        new("grid shorthand 100,*", $"<Grid ColumnDefinitions=\"100,*\"><TextBlock Text=\"x\"/>{P("Grid.Column=\"1\"")}</Grid>"),
        new("grid shorthand spaces", $"<Grid ColumnDefinitions=\"100 2* *\">{P("Grid.Column=\"1\"")}</Grid>"),
        new("grid auto sibling text", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock Text=\"Display name:\"/>{P("Grid.Column=\"1\"")}</Grid>"),
        new("grid auto sibling bold 15", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock Text=\"Workspace folder\" FontWeight=\"Bold\" FontSize=\"15\"/>{P("Grid.Column=\"1\"")}</Grid>"),
        new("grid property elements", $"<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"120\"/><ColumnDefinition/></Grid.ColumnDefinitions>{P("Grid.Column=\"1\"")}</Grid>"),
        new("grid span", $"<Grid ColumnDefinitions=\"100,100,*\">{P("Grid.ColumnSpan=\"2\"")}</Grid>"),
        new("hstack sibling button", $"<StackPanel Orientation=\"Horizontal\"><Button Content=\"Cancel\"/>{P()}</StackPanel>", Want.Bound),
        new("hstack spacing 8", $"<StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><TextBlock Text=\"Name\"/><TextBlock Text=\"Value\"/>{P()}</StackPanel>"),
        new("hstack spacing + margins", $"<StackPanel Orientation=\"Horizontal\" Spacing=\"12\"><Button Content=\"OK\" Margin=\"4\"/>{P("Margin=\"3,0,0,0\"")}</StackPanel>"),
        new("hstack spacing hidden first", $"<StackPanel Orientation=\"Horizontal\" Spacing=\"10\"><Button Content=\"Hidden\" IsVisible=\"False\"/>{P()}</StackPanel>"),
        new("vstack spacing", $"<StackPanel Spacing=\"20\"><TextBlock Text=\"a\"/>{P()}</StackPanel>"),
        new("hstack spacing bound margin", $"<StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><TextBlock Text=\"a\"/>{P("Margin=\"{Binding M}\"")}</StackPanel>", Want.Blocked),
        new("dock left button", $"<DockPanel><Button DockPanel.Dock=\"Left\" Content=\"Browse…\"/>{P()}</DockPanel>"),
        new("dock right textbox 100", $"<DockPanel><TextBox DockPanel.Dock=\"Right\" Width=\"100\"/>{P()}</DockPanel>"),
        new("dock right textbox auto", $"<DockPanel><TextBox DockPanel.Dock=\"Right\"/>{P()}</DockPanel>", Want.Blocked),   // 打字會變寬
        new("dock right checkbox", $"<DockPanel><CheckBox DockPanel.Dock=\"Right\" Content=\"Remember me\"/>{P()}</DockPanel>"),
        new("dock right radio", $"<DockPanel><RadioButton DockPanel.Dock=\"Right\" Content=\"Option\"/>{P()}</DockPanel>"),
        new("dock right label", $"<DockPanel><Label DockPanel.Dock=\"Right\" Content=\"Label\"/>{P()}</DockPanel>"),
        new("dock right toggle", $"<DockPanel><ToggleButton DockPanel.Dock=\"Right\" Content=\"Toggle\"/>{P()}</DockPanel>"),
        new("dock right repeat", $"<DockPanel><RepeatButton DockPanel.Dock=\"Right\" Content=\"Repeat\"/>{P()}</DockPanel>"),
        new("dock right hidden", $"<DockPanel><Button DockPanel.Dock=\"Right\" Content=\"Gone\" IsVisible=\"False\"/>{P()}</DockPanel>"),
        new("button 200", $"<Button Width=\"200\">{P()}</Button>"),
        new("button padding 0", $"<Button Width=\"200\" Padding=\"0\">{P()}</Button>"),
        new("togglebutton 200", $"<ToggleButton Width=\"200\">{P()}</ToggleButton>"),
        new("repeatbutton 200", $"<RepeatButton Width=\"200\">{P()}</RepeatButton>"),
        new("checkbox 200", $"<CheckBox Width=\"200\">{P()}</CheckBox>"),
        new("radiobutton 200", $"<RadioButton Width=\"200\">{P()}</RadioButton>"),
        new("label 200", $"<Label Width=\"200\">{P()}</Label>"),
        new("contentcontrol 200 padding", $"<ContentControl Width=\"200\" Padding=\"10\">{P()}</ContentControl>"),
        new("border in button stretch", $"<Button Width=\"250\" HorizontalContentAlignment=\"Stretch\"><Border Padding=\"5\">{P()}</Border></Button>"),
        new("scrollviewer default", $"<ScrollViewer>{P()}</ScrollViewer>"),
        new("scrollviewer horizontal auto", $"<ScrollViewer HorizontalScrollBarVisibility=\"Auto\">{P()}</ScrollViewer>", Want.Open),
        new("canvas", $"<Canvas>{P()}</Canvas>", Want.Open),
        new("wrappanel", $"<WrapPanel>{P()}</WrapPanel>"),
        new("size to content", P(), Want.Open, "SizeToContent=\"Width\""),
        new("textblock inline bold sibling", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock><Run Text=\"Total:\"/><Bold> 12</Bold></TextBlock>{P("Grid.Column=\"1\"")}</Grid>", Want.Blocked),
        new("textblock runs sibling", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock><Run Text=\"Total:\"/><Run Text=\"1,234\" FontSize=\"18\"/></TextBlock>{P("Grid.Column=\"1\"")}</Grid>"),
        new("runs plain", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock><Run Text=\"Total:\"/><Run Text=\"12\"/></TextBlock>{P("Grid.Column=\"1\"")}</Grid>"),
        new("runs one", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock><Run Text=\"Total:\"/></TextBlock>{P("Grid.Column=\"1\"")}</Grid>"),
        new("runs inline text", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock>Total</TextBlock>{P("Grid.Column=\"1\"")}</Grid>"),
        new("scrollviewer no autohide", $"<ScrollViewer AllowAutoHide=\"False\"><StackPanel Height=\"2000\">{P()}</StackPanel></ScrollViewer>", Want.Blocked),
        new("auto sibling fontsize 24", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock Text=\"Heading\" FontSize=\"24\"/>{P("Grid.Column=\"1\"")}</Grid>"),
        new("auto sibling other font", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock Text=\"Heading\" FontFamily=\"Consolas\"/>{P("Grid.Column=\"1\"")}</Grid>", Want.Blocked),
        new("label padding 0", $"<Label Width=\"200\" Padding=\"0\">{P()}</Label>"),
        new("checkbox padding 20", $"<CheckBox Width=\"200\" Padding=\"20,0,0,0\">{P()}</CheckBox>"),
        new("grid columnspacing", $"<Grid ColumnDefinitions=\"100,*\" ColumnSpacing=\"10\">{P("Grid.Column=\"1\"")}</Grid>", Want.Blocked),
        new("dock horizontalspacing", $"<DockPanel HorizontalSpacing=\"10\"><Button DockPanel.Dock=\"Left\" Content=\"A\"/>{P()}</DockPanel>", Want.Blocked),
        new("wrap itemspacing", $"<WrapPanel ItemSpacing=\"10\"><Button Content=\"A\"/>{P()}</WrapPanel>", Want.Blocked),
        new("stack spacing resource", $"<StackPanel Orientation=\"Horizontal\" Spacing=\"{{StaticResource Gap}}\"><StackPanel.Resources><x:Double x:Key=\"Gap\">8</x:Double></StackPanel.Resources><TextBlock Text=\"a\"/>{P()}</StackPanel>", Want.Blocked),
        new("textblock letterspacing sibling", $"<Grid ColumnDefinitions=\"Auto,*\"><TextBlock Text=\"Spaced\" LetterSpacing=\"2\"/>{P("Grid.Column=\"1\"")}</Grid>", Want.Blocked),
        new("unmodelled expander", $"<Expander Width=\"300\" IsExpanded=\"True\">{P()}</Expander>", Want.Blocked),
        new("unmodelled theme", $"<Border Width=\"300\"><Button Theme=\"{{x:Null}}\">{P()}</Button></Border>", Want.Blocked),
        new("design preview removed", $"<Design.PreviewWith><Border Width=\"10\"/></Design.PreviewWith>", Want.Bound) { },
    ];

    public static int Run(string? only)
    {
        // 照 AVALONIA_ORACLE_THEME 挑表與預設字級，跟 Pipeline 給那一趟的一樣（Simple 的預設字級是 12）
        var chrome = (OracleApp.ThemeName switch
        {
            "SimpleTheme" => ChromeTable.AvaloniaSimple(),
            "SemiTheme" => ChromeTable.AvaloniaSemi(),
            "FluentTheme" => ChromeTable.AvaloniaFluent(),
            var other => throw new ArgumentException($"--layout has no chrome table for {other}"),
        }).ForRewrittenAvalonia();
        Console.WriteLine($"theme: {OracleApp.ThemeName}, default font size {DefaultSize}");
        var fonts = new FontResolver(MetricsFile.AvaloniaInter().ToMetrics()) { AutoFallback = false, RoundUpScales = [1.0] };

        Console.WriteLine($"{"case",-36} {"Avalonia",9} {"XamlFit",9}  verdict");
        Console.WriteLine(new string('-', 100));
        int exact = 0, safe = 0, over = 0, wrong = 0;

        foreach (var c in Cases())
        {
            if (only is not null && !c.Name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            if (c.Name == "design preview removed") continue;   // 只驗改寫不會壞（下面另外檢查）
            var xaml = $"<Window {Ns} {c.Window}>{c.Body}</Window>";

            double ava;
            try { ava = AvaloniaVisible(xaml); }
            catch (Exception ex) { Console.WriteLine($"{c.Name,-36} AVALONIA FAILED {ex.GetType().Name}: {ex.Message.Split('\n')[0]}"); wrong++; continue; }

            var ours = Resolve(xaml, chrome, fonts);
            string verdict;
            if (ours.Status == WidthStatus.Known)
            {
                var diff = ours.Px - ava;
                if (c.Want == Want.Open) { verdict = "WRONG: expected no bound"; wrong++; }
                else if (c.Want == Want.Blocked) { verdict = "WRONG: expected blocked"; wrong++; }
                else if (diff > 0.5) { verdict = $"OVER by {diff:F2}  <<<<<<"; over++; }
                else if (diff >= -0.5) { verdict = "exact"; exact++; }
                else { verdict = $"safe (under by {-diff:F2})"; safe++; }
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
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{c.Name,-36} {ava,9:F2} {oursText,9}  {verdict}"));
        }

        // 改寫：設計期的預覽要拿掉，不然裡面的控制項會被當成畫面的一部分
        var design = XDocument.Parse($"<UserControl {Ns}><Design.PreviewWith><Border><TextBlock Text=\"preview\"/></Border></Design.PreviewWith><TextBlock Text=\"real\"/></UserControl>");
        AvaloniaRewrite.Rewrite(design);
        var texts = design.Descendants().Where(e => e.Name.LocalName == "TextBlock").Select(e => (string?)e.Attribute("Text")).ToList();
        if (texts is ["real"]) { Console.WriteLine($"{"design preview removed",-36} {"",9} {"",9}  exact"); exact++; }
        else { Console.WriteLine($"design preview removed: WRONG ({string.Join(",", texts)})"); wrong++; }

        Console.WriteLine();
        Console.WriteLine($"{exact} match, {safe} conservative, {over} OVER-ESTIMATES, {wrong} wrong");
        return over > 0 || wrong > 0 ? 1 : 0;
    }

    private static double DefaultSize => OracleApp.ThemeName == "SimpleTheme" ? 12 : 14;

    private static AvailableWidth Resolve(string xaml, ChromeTable chrome, FontResolver fonts)
    {
        var doc = XDocument.Parse(xaml, LoadOptions.PreserveWhitespace);
        AvaloniaRewrite.Rewrite(doc, themeWeights: chrome.FontWeights);
        doc.AddAnnotation(new SourceFile("oracle.axaml"));
        var styles = new StyleIndex();
        styles.Add(doc, "oracle.axaml");
        var measurer = new ElementMeasurer(fonts, styles, chrome, "Inter", DefaultSize);
        var resolver = new WidthResolver(chrome, styles, measurer);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var probe = doc.Descendants().First(e => (string?)e.Attribute(x + "Name") == "probe");
        return resolver.Resolve(probe);
    }

    /// <summary>probe 實際看得見多寬：自己的寬度，跟每一層會裁切的祖先取交集。</summary>
    private static double AvaloniaVisible(string xaml)
    {
        var window = AvaloniaRuntimeXamlLoader.Parse<Window>(xaml);
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        try
        {
            var probe = window.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "probe")
                        ?? throw new InvalidOperationException("no element named probe");
            // ⚠ 不能只看 probe 自己的寬度：放不下的 TextBlock 在 Avalonia 會把期望寬度縮成「放得下的那幾個字」，
            //   靠左排的時候（CheckBox 的內容預設靠左）它的 Bounds 比留給它的空間窄 —— 量到的是字，不是空間。
            //   留給它的空間是上一次 Measure 給的限制；無限寬（水平 StackPanel）時就用它自己的寬度，再讓祖先裁。
            var constraint = Avalonia.Layout.LayoutInformation.GetPreviousMeasureConstraint(probe)?.Width ?? double.PositiveInfinity;
            constraint = Math.Min(constraint - probe.Margin.Left - probe.Margin.Right, Math.Min(probe.MaxWidth, double.IsNaN(probe.Width) ? double.PositiveInfinity : probe.Width));
            if (probe is TextBlock tb) constraint -= tb.Padding.Left + tb.Padding.Right;
            var own = probe.Bounds.Width - (probe is TextBlock t2 ? t2.Padding.Left + t2.Padding.Right : 0);
            double left = probe is TextBlock t3 ? t3.Padding.Left : 0;
            double right = left + (double.IsInfinity(constraint) ? own : Math.Max(constraint, own));
            for (Visual? cur = probe.GetVisualParent(); cur is not null; cur = cur.GetVisualParent())
            {
                if (!(cur.ClipToBounds || cur is ScrollContentPresenter || cur is TopLevel)) continue;
                if (probe.TranslatePoint(new Point(0, 0), cur) is not { } origin) continue;
                left = Math.Max(left, -origin.X);
                right = Math.Min(right, cur.Bounds.Width - origin.X);
            }
            return Math.Max(0, right - left);
        }
        finally { window.Close(); }
    }
}
