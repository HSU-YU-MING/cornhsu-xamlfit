using System.Xml.Linq;
using XamlFit.Core.Analysis;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// XamlFit 量 WinUI 3 的檔：改寫（<see cref="WinUiRewrite"/>）、內距表（<c>winui-chrome.json</c>）、
/// 專案檔分出 WinUI 3 與 UWP、跟 WPF 那一趟併在一起。版面的數字由 prototype/WinUiOracle --layout 對過真的 WinUI 3；
/// 這裡守的是那些規則不會被改掉。
/// </summary>
public class WinUiMeasureTests
{
    private const string WinNs = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:local=\"using:Demo\"";
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static XDocument Rewritten(string body)
    {
        var doc = XDocument.Parse($"<Page {WinNs}>{body}</Page>", LoadOptions.PreserveWhitespace);
        WinUiRewrite.Rewrite(doc);
        return doc;
    }

    private static string? ReasonOf(XElement el) => WinUiRewrite.UnmodelledReason(el.Name.NamespaceName);

    // ── 改寫 ──

    [Fact]
    public void Measured_elements_stay_and_the_rest_carry_a_reason()
    {
        var doc = Rewritten("<StackPanel><Button Content=\"OK\"/><NavigationView/><Expander Header=\"More\"/></StackPanel>");
        Assert.Contains(doc.Descendants(), e => e.Name == Wpf + "Button");
        var nav = doc.Descendants().Single(e => e.Name.LocalName == "NavigationView");
        Assert.StartsWith(WinUiRewrite.ReasonPrefix, ReasonOf(nav));
        Assert.Contains("does not model WinUI's NavigationView", ReasonOf(nav));

        // ⚠ Expander 在 WPF 的內距表裡有：沒搬走的話會拿 WPF 的數字量 WinUI 的 Expander
        var expander = doc.Descendants().Single(e => e.Name.LocalName == "Expander");
        Assert.NotEqual(Wpf, expander.Name.Namespace);

        var info = ChromeTable.WinUi().Lookup(nav.Name);
        Assert.Equal(ChromeKind.Unknown, info.Kind);
        Assert.Contains("NavigationView", info.Why);
    }

    [Fact]
    public void Property_elements_follow_their_owner()
    {
        var doc = Rewritten("<NavigationView><NavigationView.MenuItems><TextBlock Text=\"a\"/></NavigationView.MenuItems></NavigationView>");
        Assert.NotEqual(Wpf, doc.Descendants().Single(e => e.Name.LocalName == "NavigationView.MenuItems").Name.Namespace);
    }

    [Fact]
    public void XBind_and_ThemeResource_become_their_wpf_shapes()
    {
        var doc = Rewritten("<TextBlock Text=\"{x:Bind Vm.Title}\" Foreground=\"{ThemeResource TextFillColorPrimaryBrush}\"/>");
        var tb = doc.Descendants(Wpf + "TextBlock").Single();
        Assert.Equal("{Binding Vm.Title}", (string?)tb.Attribute("Text"));
        Assert.Equal("{DynamicResource TextFillColorPrimaryBrush}", (string?)tb.Attribute("Foreground"));
    }

    /// <summary>.resw 的值蓋過 XAML 寫的字：字面值不是畫面上的字，換成資源鍵；指到別份 .resw 的不讀。</summary>
    [Fact]
    public void XUid_text_is_a_resource_key_not_the_literal()
    {
        var doc = Rewritten("<StackPanel><TextBlock x:Uid=\"Greeting\" Text=\"Hello\"/><Button x:Uid=\"Save\"/><TextBlock x:Uid=\"/Other/Key\" Text=\"x\"/></StackPanel>");
        Assert.Equal("{loc:Uid Greeting.Text}", (string?)doc.Descendants(Wpf + "TextBlock").Single().Attribute("Text"));
        Assert.Equal("{loc:Uid Save.Content}", (string?)doc.Descendants(Wpf + "Button").Single().Attribute("Content"));
        var other = doc.Descendants().Single(e => e.Name.LocalName == "TextBlock" && e.Name.Namespace != Wpf);
        Assert.Contains("x:Uid \"/Other/Key\"", ReasonOf(other));
        Assert.Equal("Greeting.Text", XamlScanner.ResourceKeyOf("{loc:Uid Greeting.Text}"));
    }

    [Fact]
    public void Horizontal_spacing_becomes_left_margins()
    {
        var doc = Rewritten("<StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><Button/><Button Margin=\"2\"/><TextBlock/></StackPanel>");
        var m = doc.Descendants(Wpf + "StackPanel").Single().Elements().Select(e => (string?)e.Attribute("Margin")).ToList();
        Assert.Equal([null, "10,2,2,2", "8,0,0,0"], m);
        Assert.Null(doc.Descendants(Wpf + "StackPanel").Single().Attribute("Spacing"));
    }

    [Fact]
    public void Spacing_over_a_bound_margin_blocks_the_panel()
    {
        var doc = Rewritten("<StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><Button/><Button Margin=\"{Binding M}\"/></StackPanel>");
        var panel = doc.Descendants().Single(e => e.Name.LocalName == "StackPanel");
        Assert.Contains("Margin is not a literal", ReasonOf(panel));
    }

    [Fact]
    public void Character_spacing_is_not_modelled_and_row_spacing_is_dropped()
    {
        var doc = Rewritten("<StackPanel><Grid RowSpacing=\"4\"/><TextBlock CharacterSpacing=\"200\"/><TextBlock CharacterSpacing=\"0\"/></StackPanel>");
        var grid = doc.Descendants().Single(e => e.Name.LocalName == "Grid");
        Assert.Equal(Wpf + "Grid", grid.Name);
        Assert.Null(grid.Attribute("RowSpacing"));
        var texts = doc.Descendants().Where(e => e.Name.LocalName == "TextBlock").ToList();
        Assert.Contains("CharacterSpacing", ReasonOf(texts[0]));
        Assert.Equal(Wpf + "TextBlock", texts[1].Name);
    }

    /// <summary>
    /// ColumnSpacing → 欄與欄之間插一欄固定寬；欄號 c → 2c、跨 k 欄 → 2k−1（WinUiOracle「columnspacing …」各案逐一對過）。
    /// ⚠ 這兩個式子錯一個，子元素就落進間距那一欄（寬度剛好是間距）—— 那是一個看起來很精確的錯數字。
    /// </summary>
    [Fact]
    public void Column_spacing_becomes_spacer_columns_and_children_move()
    {
        var doc = Rewritten("<Grid ColumnSpacing=\"12\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"80\"/><ColumnDefinition/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>"
            + "<TextBlock x:Name=\"a\"/><TextBlock x:Name=\"b\" Grid.Column=\"1\"/><TextBlock x:Name=\"c\" Grid.Column=\"2\" Grid.ColumnSpan=\"1\"/><TextBlock x:Name=\"d\" Grid.ColumnSpan=\"2\"/></Grid>");
        var grid = doc.Descendants(Wpf + "Grid").Single();
        Assert.Null(grid.Attribute("ColumnSpacing"));
        Assert.Equal(["80", "12", null, "12", "Auto"],
            grid.Element(Wpf + "Grid.ColumnDefinitions")!.Elements().Select(c => (string?)c.Attribute("Width")).ToList());
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        string? Col(string name, string attr) => (string?)grid.Elements().Single(e => (string?)e.Attribute(x + "Name") == name).Attribute(attr);
        Assert.Null(Col("a", "Grid.Column"));
        Assert.Equal("2", Col("b", "Grid.Column"));
        Assert.Equal("4", Col("c", "Grid.Column"));
        Assert.Equal("1", Col("c", "Grid.ColumnSpan"));
        Assert.Equal("3", Col("d", "Grid.ColumnSpan"));
    }

    [Fact]
    public void Column_spacing_with_fewer_than_two_columns_is_dropped()
    {
        var doc = Rewritten("<StackPanel><Grid ColumnSpacing=\"12\"><TextBlock/></Grid><Grid ColumnSpacing=\"{StaticResource Gap}\"><TextBlock/></Grid></StackPanel>");
        var grids = doc.Descendants().Where(e => e.Name.LocalName == "Grid").ToList();
        Assert.All(grids, g => Assert.Equal(Wpf + "Grid", g.Name));
        Assert.All(grids, g => Assert.Single(g.Elements()));
    }

    /// <summary>子元素在哪一欄讀不出來的時候換不了：整個 Grid 量不到，不是照第 0 欄猜。</summary>
    [Theory]
    [InlineData("<Grid ColumnSpacing=\"{StaticResource Gap}\">{0}<TextBlock Grid.Column=\"1\"/></Grid>", "ColumnSpacing is not a literal")]
    [InlineData("<Grid ColumnSpacing=\"8\">{0}<TextBlock Grid.Column=\"{Binding C}\"/></Grid>", "Grid.Column or Grid.ColumnSpan is not a literal")]
    [InlineData("<Grid ColumnSpacing=\"8\">{0}<TextBlock Grid.ColumnSpan=\"0\"/></Grid>", "Grid.Column or Grid.ColumnSpan is not a literal")]
    [InlineData("<Grid ColumnSpacing=\"8\"><Grid.Resources><Style TargetType=\"TextBlock\"><Setter Property=\"Grid.Column\" Value=\"1\"/></Style></Grid.Resources>{0}<TextBlock/></Grid>", "a Setter in this file sets Grid.Column")]
    public void Column_spacing_blocks_when_a_child_column_is_unknown(string grid, string why)
    {
        var doc = Rewritten(grid.Replace("{0}", "<Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition/></Grid.ColumnDefinitions>", StringComparison.Ordinal));
        Assert.Contains(why, ReasonOf(doc.Descendants().First(e => e.Name.LocalName == "Grid")));
    }

    /// <summary>ComboBox 量過了（關起來的框：選中項目畫在 ContentPresenter 上），ComboBoxItem 跟著它。</summary>
    [Fact]
    public void ComboBox_is_measured()
    {
        var doc = Rewritten("<ComboBox SelectedIndex=\"0\"><ComboBoxItem Content=\"One\"/></ComboBox>");
        Assert.Single(doc.Descendants(Wpf + "ComboBox"));
        Assert.Single(doc.Descendants(Wpf + "ComboBoxItem"));
    }

    // ── 樣式設的 Spacing／ColumnSpacing：改寫看不到樣式，WidthResolver 看得到 ──

    private static AvailableWidth ResolveWinUi(string body, (string File, string Xaml)[]? dictionaries = null)
    {
        var doc = XDocument.Parse($"<Page {WinNs}>{body}</Page>", LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        WinUiRewrite.Rewrite(doc);
        doc.AddAnnotation(new SourceFile("Page.xaml"));
        var table = ChromeTable.WinUi();
        var styles = new StyleIndex();
        styles.Add(doc, "Page.xaml");
        foreach (var (name, content) in dictionaries ?? [])
        {
            var d = XDocument.Parse(content);
            WinUiRewrite.Rewrite(d);
            styles.Add(d, name);
        }
        var measurer = new ElementMeasurer(Fonts(), styles, table, MonoFamily, 14);
        return new WidthResolver(table, styles, measurer).Resolve(Probe(doc));
    }

    private const string Dictionary = "<ResourceDictionary " + WinNs + ">{0}</ResourceDictionary>";

    /// <summary>
    /// autodarkmode 的 CustomStyles.xaml 用樣式設 StackPanel 的 Spacing。當成 0 就是多給字空間（WinUiOracle「hstack spacing from style」：
    /// WinUI 343、照 0 算 363）。樣式在別的檔也一樣擋。
    /// </summary>
    [Fact]
    public void Spacing_from_a_style_blocks_a_horizontal_panel()
    {
        var body = "<Border Width=\"400\"><StackPanel Orientation=\"Horizontal\" Style=\"{StaticResource Row}\"><TextBlock Text=\"Name\"/><TextBlock x:Name=\"probe\" Text=\"x\"/></StackPanel></Border>";
        var dict = Dictionary.Replace("{0}", "<Style x:Key=\"Row\" TargetType=\"StackPanel\"><Setter Property=\"Spacing\" Value=\"20\"/></Style>", StringComparison.Ordinal);
        var blocked = ResolveWinUi(body, [("Styles.xaml", dict)]);
        Assert.Equal(WidthStatus.Unmeasurable, blocked.Status);
        Assert.Contains("Spacing comes from a style", blocked.Reason);

        // 對照組：同一段沒有那個樣式 → 量得到
        var plain = ResolveWinUi(body.Replace(" Style=\"{StaticResource Row}\"", "", StringComparison.Ordinal));
        Assert.Equal(WidthStatus.Known, plain.Status);

        // 樣式設 0 等於沒設
        var zero = ResolveWinUi(body, [("Styles.xaml", dict.Replace("\"20\"", "\"0\"", StringComparison.Ordinal))]);
        Assert.Equal(WidthStatus.Known, zero.Status);
    }

    /// <summary>元素自己寫的 Spacing 改寫時照 Orientation 屬性丟掉了（垂直）；樣式把它變成水平的時候要說量不到。</summary>
    [Fact]
    public void Own_spacing_on_a_panel_made_horizontal_by_a_style_blocks()
    {
        var r = ResolveWinUi("<Border Width=\"400\"><Border.Resources><Style TargetType=\"StackPanel\"><Setter Property=\"Orientation\" Value=\"Horizontal\"/></Style></Border.Resources>"
            + "<StackPanel Spacing=\"20\"><TextBlock Text=\"Name\"/><TextBlock x:Name=\"probe\" Text=\"x\"/></StackPanel></Border>");
        Assert.Equal(WidthStatus.Unmeasurable, r.Status);
        Assert.Contains("written for a vertical panel", r.Reason);
    }

    [Fact]
    public void Column_spacing_from_a_style_blocks_a_grid_with_columns()
    {
        var style = "<Border.Resources><Style TargetType=\"Grid\"><Setter Property=\"ColumnSpacing\" Value=\"24\"/></Style></Border.Resources>";
        var two = ResolveWinUi($"<Border Width=\"400\">{style}<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"100\"/><ColumnDefinition/></Grid.ColumnDefinitions><TextBlock x:Name=\"probe\" Grid.Column=\"1\" Text=\"x\"/></Grid></Border>");
        Assert.Equal(WidthStatus.Unmeasurable, two.Status);
        Assert.Contains("ColumnSpacing comes from a style", two.Reason);

        // 一欄的 Grid 沒有欄間距可言
        var one = ResolveWinUi($"<Border Width=\"400\">{style}<Grid><TextBlock x:Name=\"probe\" Text=\"x\"/></Grid></Border>");
        Assert.Equal(WidthStatus.Known, one.Status);
    }

    /// <summary>WPF 的面板沒有 Padding／BorderThickness：包一層 Border，版面屬性搬上去。</summary>
    [Fact]
    public void Panel_insets_become_a_border()
    {
        var doc = Rewritten("<Grid Padding=\"10\" Width=\"200\" Grid.Column=\"1\"><TextBlock/></Grid>");
        var border = doc.Descendants(Wpf + "Border").Single();
        Assert.Equal("10", (string?)border.Attribute("Padding"));
        Assert.Equal("200", (string?)border.Attribute("Width"));
        Assert.Equal("1", (string?)border.Attribute("Grid.Column"));
        var grid = Assert.Single(border.Elements());
        Assert.Equal(Wpf + "Grid", grid.Name);
        Assert.Null(grid.Attribute("Width"));
    }

    // ── 內距表 ──

    /// <summary>數字來自 WinUiOracle --chrome-json（Windows App SDK 1.7）。改了表要重量，不是改這裡。</summary>
    [Theory]
    [InlineData("Button", 24)]
    [InlineData("HyperlinkButton", 24)]
    [InlineData("CheckBox", 28)]
    [InlineData("TextBox", 18)]
    [InlineData("ScrollViewer", 0)]
    [InlineData("ComboBox", 50)]
    public void Chrome_comes_from_the_winui_oracle(string control, double width)
    {
        var info = ChromeTable.WinUi().Lookup(Wpf + control);
        Assert.Equal(ChromeKind.Control, info.Kind);
        Assert.Equal(width, info.Chrome, 3);
    }

    /// <summary>WinUI 的解析器不做 WPF 的複合字型後備：度量檔裡畫不出來的字就是量不到（DirectWrite 的後備沒量過）。</summary>
    [Fact]
    public void Winui_fonts_do_not_borrow_wpf_fallback()
    {
        var fonts = Fonts(Mono(cjk: false)).ForWinUi([1.0]);
        var lookup = fonts.Resolve(MonoFamily, 400, FontStyleKind.Normal, MonoFamily, "en-US");
        Assert.False(TextMeasure.Measure("中文", lookup, 10).IsReliable);
        Assert.Equal(13, TextMeasure.Measure("abcde", lookup, 5.1).WidthPx);   // 12.75 進位到 13
    }

    // ── 掃描：專案檔分出 WinUI 3，兩趟併在一起 ──

    private static XamlScanner Scanner(bool winUi, string[]? exclude = null)
    {
        var fonts = Fonts();
        var pass = winUi
            ? new XamlScanner(ChromeTable.WinUi(),
                new ScanOptions { NativeDialect = XamlScanner.WinUi3Dialect, DefaultFontFamily = MonoFamily, DefaultFontSize = 14, DefaultFontPinned = true, ExcludeGlobs = exclude ?? [] },
                fonts.ForWinUi([1.0]))
            : null;
        return new XamlScanner(Chrome, new ScanOptions { DefaultFontFamily = MonoFamily, DefaultFontSize = MonoSize, ExcludeGlobs = exclude ?? [] }, fonts) { WinUi = pass };
    }

    private const string WinUi3Project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseWinUI>true</UseWinUI></PropertyGroup></Project>";
    private const string UwpProject = "<Project><PropertyGroup><TargetPlatformIdentifier>UAP</TargetPlatformIdentifier></PropertyGroup></Project>";
    private static readonly string Page = $"<Page {WinNs}><Button Width=\"80\" Content=\"Save\"/></Page>";

    private static readonly (string, string)[] Mixed =
    [
        ("App/App.csproj", WinUi3Project),
        ("App/MainPage.xaml", Page),
        ("Old/Old.csproj", UwpProject),
        ("Old/MainPage.xaml", Page),
        ("Wpf/Old.xaml", $"<Window {Ns} xmlns:local=\"clr-namespace:Demo\" Width=\"300\"><Button Content=\"Wpf\"/></Window>"),
    ];

    [Fact]
    public void Winui3_files_are_measured_with_the_winui_table_and_uwp_stays_named()
    {
        var dir = TempProject(Mixed);
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            var site = scan.Sites.Single(s => s.Text == "Save");
            Assert.Equal(XamlScanner.WinUi3Dialect, site.Platform);
            Assert.Equal(14, site.FontSize);
            Assert.Equal(WidthStatus.Known, site.Width.Status);
            Assert.Equal(56, site.Width.Px, 3);   // 80 − WinUI Button 的 24（WPF 的表會給別的數字）

            // UWP 專案沒有 App.xaml（不知道用哪一套樣式）：照樣點名、不分析，方言名講原因（UwpMeasureTests 有量得到的那幾種）
            var foreign = Assert.Single(scan.ForeignFiles);
            Assert.Equal("UWP (no App.xaml next to the project: styles unknown)", foreign.Dialect);
            Assert.Equal("Old/MainPage.xaml", foreign.File.Replace('\\', '/'));
            Assert.Equal("WPF", scan.Sites.Single(s => s.Text == "Wpf").Platform);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void Without_the_winui_pass_winui3_files_are_named_not_analysed()
    {
        var dir = TempProject(Mixed);
        try
        {
            var scan = Scanner(winUi: false).Scan(dir);
            Assert.Equal(["Wpf"], scan.Sites.Select(s => s.Text));
            Assert.Contains(scan.ForeignFiles, f => f.Dialect == XamlScanner.WinUi3Dialect);
            Assert.Contains(scan.ForeignFiles, f => f.Dialect.StartsWith("UWP (", StringComparison.Ordinal));
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 往上找不到專案檔、Uno、只在 Directory.Build.props 宣告的：前兩種不猜，第三種照 MSBuild 的匯入規則算數。
    /// </summary>
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("<Project Sdk=\"Uno.Sdk\"><PropertyGroup><UseWinUI>true</UseWinUI></PropertyGroup></Project>", null, false)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"/>", "<Project><PropertyGroup><UseWinUI>true</UseWinUI></PropertyGroup></Project>", true)]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.WindowsAppSDK\"/></ItemGroup></Project>", null, true)]
    public void The_project_file_decides_winui3(string? project, string? props, bool analysed)
    {
        var files = new List<(string, string)> { ("App/MainPage.xaml", Page) };
        if (project is not null) files.Add(("App/App.csproj", project));
        if (props is not null) files.Add(("Directory.Build.props", props));
        var dir = TempProject([.. files]);
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            Assert.Equal(analysed, scan.Sites.Any(s => s.Text == "Save"));
            Assert.Equal(!analysed, scan.ForeignFiles.Any(f => f.Dialect == XamlScanner.WinUiDialect));
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 掃描器讀 WinUI 的檔時真的有改寫：Grid 的 Padding 在 WPF 的引擎裡不存在，沒改寫的話可用寬度是 200 不是 160；
    /// x:Uid 的字是資源鍵，不是 XAML 上寫的字。
    /// </summary>
    [Fact]
    public void The_scanner_rewrites_winui_files()
    {
        var dir = TempProject(
            ("App/App.csproj", WinUi3Project),
            ("App/MainPage.xaml", $"<Page {WinNs}><Grid Width=\"200\" HorizontalAlignment=\"Left\" Padding=\"20\"><StackPanel><TextBlock Text=\"Hello\"/><TextBlock x:Uid=\"Greeting\" Text=\"Hi\"/></StackPanel></Grid></Page>"));
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            var hello = scan.Sites.Single(s => s.Text == "Hello");
            Assert.Equal(160, hello.Width.Px, 3);
            Assert.DoesNotContain(scan.Sites, s => s.Text == "Hi");
            Assert.Contains(scan.Sites, s => s.ResourceKey == "App/App.csproj|Greeting.Text");
        }
        finally { Cleanup(dir); }
    }

    // ── .resw：x:Uid 的字從所屬專案的 Resources.resw 來（XamlScanner.Resw.cs）──

    private static string Resw(params (string Key, string Value)[] entries) =>
        "<root>" + string.Concat(entries.Select(e => $"<data name=\"{e.Key}\" xml:space=\"preserve\"><value>{e.Value}</value></data>")) + "</root>";

    private static string UidPage(string element) => $"<Page {WinNs}>{element}</Page>";

    /// <summary>來源語言的 .resw 給「目前多寬」，其他語言的拿去 check；資料夾名稱的大小寫不拘（PowerToys 是 en-us）。</summary>
    [Fact]
    public void Uid_text_comes_from_the_projects_resw()
    {
        var dir = TempProject(
            ("App/App.csproj", WinUi3Project),
            ("App/MainPage.xaml", UidPage("<Button Width=\"80\" x:Uid=\"Save\" Content=\"S\"/>")),
            ("App/Strings/en-us/Resources.resw", Resw(("Save.Content", "Save"))),
            ("App/Strings/de-DE/Resources.resw", Resw(("Save.Content", "Speichern unter einem neuen Namen"))));
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            var neutral = Assert.Single(scan.Strings, s => s.Culture == ResxReader.NeutralCulture);
            Assert.Equal("Save", neutral.Values["App/App.csproj|Save.Content"]);
            var site = Assert.Single(scan.Sites, s => s.ResourceKey == "App/App.csproj|Save.Content");
            Assert.Equal("Save", site.SourceText);

            var fonts = Fonts();
            var budget = new BudgetAnalyzer(fonts, MonoFamily).Analyze(scan, "");
            var result = new CheckAnalyzer(fonts, MonoFamily, 0).Analyze(scan, budget, scan.Strings, pseudo: false);
            var finding = Assert.Single(result.Findings, f => f.Kind == FitKind.Overflow);
            Assert.Equal("de-DE", finding.Culture);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 同一個鍵在兩個專案是兩句話：各量各的。⚠ 併成一張表的話，後讀到的那一份會被另一個專案的字蓋掉（或反過來），
    /// 錯在哪一邊都說不準。巢狀專案的 .resw 也不歸外面那個。
    /// </summary>
    [Fact]
    public void Each_project_reads_its_own_resw()
    {
        var dir = TempProject(
            ("A/A.csproj", WinUi3Project),
            ("A/Page.xaml", UidPage("<TextBlock x:Uid=\"Title\"/>")),
            ("A/Strings/en-US/Resources.resw", Resw(("Title.Text", "Short"))),
            ("B/B.csproj", WinUi3Project),
            ("B/Page.xaml", UidPage("<TextBlock x:Uid=\"Title\"/>")),
            ("B/Strings/en-US/Resources.resw", Resw(("Title.Text", "A much longer title"))),
            ("B/Inner/Inner.csproj", WinUi3Project),
            ("B/Inner/Page.xaml", UidPage("<TextBlock x:Uid=\"Other\"/>")),
            ("B/Inner/Strings/en-US/Resources.resw", Resw(("Other.Text", "Inner"))));
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            Assert.Equal("Short", Assert.Single(scan.Sites, s => s.ResourceKey == "A/A.csproj|Title.Text").SourceText);
            Assert.Equal("A much longer title", Assert.Single(scan.Sites, s => s.ResourceKey == "B/B.csproj|Title.Text").SourceText);
            var keys = scan.Strings.SelectMany(s => s.Values.Keys).ToList();
            Assert.Contains("B/Inner/Inner.csproj|Other.Text", keys);
            Assert.DoesNotContain("B/B.csproj|Other.Text", keys);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>--exclude 排除的資料夾裡的 .resw 不讀（路徑跟 XAML 一樣相對掃描根比）。</summary>
    [Fact]
    public void An_excluded_resw_is_not_read()
    {
        var dir = TempProject(
            ("App/App.csproj", WinUi3Project),
            ("App/Page.xaml", UidPage("<TextBlock x:Uid='Hi'/>")),
            ("App/Strings/en-US/Resources.resw", Resw(("Hi.Text", "Hello"))),
            ("App/Strings/de-DE/Resources.resw", Resw(("Hi.Text", "Hallo"))));
        try
        {
            var scan = Scanner(winUi: true, exclude: ["/App/Strings/de-DE/"]).Scan(dir);
            Assert.Contains(scan.Strings, s => s.Culture == ResxReader.NeutralCulture);
            Assert.DoesNotContain(scan.Strings, s => s.Culture == "de-DE");
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 讀不進來的 .resw 要點名，不能當成「那個語言沒有字」靜靜跳過（2026-12-24 稽核：.resx 那邊
    /// 多一行 DOCTYPE 整個德文就從檢查裡消失、exit 0；.resw 走同一個讀取器，同一個洞）。
    /// </summary>
    [Fact]
    public void An_unreadable_resw_is_named_not_dropped()
    {
        var dir = TempProject(
            ("App/App.csproj", WinUi3Project),
            ("App/Page.xaml", UidPage("<TextBlock x:Uid='Hi'/>")),
            ("App/Strings/en-US/Resources.resw", Resw(("Hi.Text", "Hello"))),
            ("App/Strings/de-DE/Resources.resw", "<!DOCTYPE root>" + Resw(("Hi.Text", "Hallo"))));
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            Assert.DoesNotContain(scan.Strings, s => s.Culture == "de-DE");
            var broken = Assert.Single(scan.UnreadableStringTables);
            Assert.Equal("App/Strings/de-DE/Resources.resw", broken.File);
            Assert.Equal("de-DE", broken.Culture);
            // --only 不縮它：那是「工具沒看到什麼」
            Assert.Single(scan.Only(["App/Page.xaml"], dir, out _).UnreadableStringTables);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>專案的 DefaultLanguage 那一份才是來源語言；en-US 在這裡是譯文。</summary>
    [Fact]
    public void The_default_language_resw_is_the_source()
    {
        var project = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseWinUI>true</UseWinUI><DefaultLanguage>zh-tw</DefaultLanguage></PropertyGroup></Project>";
        var dir = TempProject(
            ("App/App.csproj", project),
            ("App/Page.xaml", UidPage("<TextBlock x:Uid=\"Hi\"/>")),
            ("App/Strings/zh-TW/Resources.resw", Resw(("Hi.Text", "你好"))),
            ("App/Strings/en-US/Resources.resw", Resw(("Hi.Text", "Hello"))));
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            Assert.Equal("你好", Assert.Single(scan.Sites, s => s.ResourceKey == "App/App.csproj|Hi.Text").SourceText);
            Assert.Contains(scan.Strings, s => s.Culture == "en-US" && s.Values.ContainsKey("App/App.csproj|Hi.Text"));
        }
        finally { Cleanup(dir); }
    }

    [Theory]
    [InlineData("App/Strings/en-us/Resources.resw", "Resources", "en-US")]
    [InlineData("App/Strings/zh-hant-tw/Resources.resw", "Resources", "zh-Hant-TW")]
    [InlineData("App/Strings/Resources.lang-de-de.resw", "Resources", "de-DE")]
    [InlineData("App/Strings/Resources.scale-100_language-fr.resw", "Resources", "fr")]
    [InlineData("App/Strings/Resources.resw", "Resources", null)]
    [InlineData("App/Strings/lang-ja/Errors.resw", "Errors", "ja")]
    public void Resw_language_comes_from_the_file_name_or_its_folder(string path, string map, string? culture)
    {
        var id = XamlScanner.ReswIdentity(path);
        Assert.NotNull(id);
        Assert.Equal(map, id.Value.Map);
        Assert.Equal(culture, id.Value.Culture);
    }

    /// <summary>檔名有別的限定詞、沒有語言的（高對比那一份）不是預設的字。</summary>
    [Fact]
    public void A_resw_qualified_by_something_else_is_not_read()
    {
        Assert.Null(XamlScanner.ReswIdentity("App/Strings/Resources.contrast-high.resw"));
    }

    /// <summary>WinUI 的字用 WinUI 的字型與字級量（14），不是 WPF 那一趟的預設字級（這裡 10）。</summary>
    [Fact]
    public void Check_measures_winui_text_at_its_own_size()
    {
        var dir = TempProject(
            ("App/App.csproj", WinUi3Project),
            ("App/MainPage.xaml", $"<Page {WinNs}><Button Width=\"80\" Content=\"A very long button label\"/></Page>"));
        try
        {
            var scan = Scanner(winUi: true).Scan(dir);
            var fonts = Fonts();
            var budget = new BudgetAnalyzer(fonts, MonoFamily).Analyze(scan, "");
            var result = new CheckAnalyzer(fonts, MonoFamily, 0).Analyze(scan, budget, [], pseudo: false);
            var finding = Assert.Single(result.Findings, f => f.Text == "A very long button label");
            Assert.Equal(FitKind.Overflow, finding.Kind);
            Assert.Equal(24 * 7, finding.ActualPx, 3);   // 24 個字 × 0.5 em × 14
        }
        finally { Cleanup(dir); }
    }
}
