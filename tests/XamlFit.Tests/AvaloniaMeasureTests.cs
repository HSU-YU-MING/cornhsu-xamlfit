using System.Xml.Linq;
using XamlFit.Core.Analysis;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// XamlFit 量 Avalonia 的檔（ROADMAP 0.x 第 6 項）：改寫成 WPF 引擎讀得懂的形狀、專案樣式與主題的關卡、
/// 寬度進位到像素、跟 WPF 那一趟併在一起。版面的數字由 prototype/AvaloniaOracle --layout 對過真的 Avalonia；
/// 這裡守的是那些規則不會被改掉。
/// </summary>
public class AvaloniaMeasureTests
{
    private const string AvaNs = "xmlns=\"https://github.com/avaloniaui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private static readonly XNamespace Ava = AvaloniaRewrite.AvaloniaNamespace;
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private const string FluentApp = $"""
        <Application {AvaNs} x:Class="Demo.App">
          <Application.Styles><FluentTheme /></Application.Styles>
        </Application>
        """;

    private static XDocument Rewritten(string body, AvaloniaProject? project = null, string rel = "Main.axaml")
    {
        var doc = XDocument.Parse($"<Window {AvaNs}>{body}</Window>", LoadOptions.PreserveWhitespace);
        AvaloniaRewrite.Rewrite(doc, project, rel);
        return doc;
    }

    private static string? ReasonOf(XElement el) => AvaloniaRewrite.UnmodelledReason(el.Name.NamespaceName);

    // ── 改寫 ──

    [Fact]
    public void Verified_elements_become_wpf_and_the_rest_carry_a_reason()
    {
        var doc = Rewritten("<StackPanel><Button Content=\"OK\"/><Expander Header=\"More\"/></StackPanel>");
        Assert.Equal(Wpf + "Window", doc.Root!.Name);
        Assert.Contains(doc.Descendants(), e => e.Name == Wpf + "Button");
        var expander = doc.Descendants().Single(e => e.Name.LocalName == "Expander");
        Assert.StartsWith(AvaloniaRewrite.ReasonPrefix, ReasonOf(expander));
        Assert.Contains("does not model Avalonia's Expander", ReasonOf(expander));

        // 內距表說得出原因（不是「表裡沒有」）
        var info = ChromeTable.AvaloniaFluent().ForRewrittenAvalonia().Lookup(expander.Name);
        Assert.Equal(ChromeKind.Unknown, info.Kind);
        Assert.Contains("Expander", info.Why);
    }

    [Fact]
    public void Design_time_content_is_removed()
    {
        var doc = Rewritten("<Design.PreviewWith><Border><TextBlock Text=\"preview\"/></Border></Design.PreviewWith><TextBlock Text=\"real\"/>");
        Assert.Equal(["real"], doc.Descendants().Where(e => e.Name.LocalName == "TextBlock").Select(e => (string?)e.Attribute("Text")));
    }

    [Fact]
    public void Grid_shorthand_becomes_property_elements()
    {
        var doc = Rewritten("<Grid ColumnDefinitions=\"Auto, 2* 100\" RowDefinitions=\"*\"/>");
        var cols = doc.Descendants(Wpf + "ColumnDefinition").Select(c => (string?)c.Attribute("Width")).ToList();
        Assert.Equal(["Auto", "2*", "100"], cols);
        Assert.Single(doc.Descendants(Wpf + "RowDefinition"));
        Assert.Null(doc.Descendants(Wpf + "Grid").Single().Attribute("ColumnDefinitions"));
    }

    [Fact]
    public void IsVisible_becomes_Visibility()
    {
        var doc = Rewritten("<StackPanel><Button IsVisible=\"False\"/><Button IsVisible=\"{Binding Shown}\"/></StackPanel>");
        var v = doc.Descendants(Wpf + "Button").Select(b => (string?)b.Attribute("Visibility")).ToList();
        Assert.Equal(["Collapsed", "{Binding Shown}"], v);
    }

    /// <summary>水平 Spacing 換成第二個起的左邊距；子元素的 Margin 讀不出來就不能換，整個面板量不到。</summary>
    [Fact]
    public void Horizontal_spacing_becomes_left_margins()
    {
        var doc = Rewritten("<StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><Button/><Button Margin=\"4\"/><Button/></StackPanel>");
        var margins = doc.Descendants(Wpf + "Button").Select(b => (string?)b.Attribute("Margin")).ToList();
        Assert.Equal([null, "12,4,4,4", "8,0,0,0"], margins);

        var bound = Rewritten("<StackPanel Orientation=\"Horizontal\" Spacing=\"8\"><Button/><Button Margin=\"{Binding M}\"/></StackPanel>");
        Assert.Contains("Margin is not a literal", ReasonOf(bound.Descendants().Single(e => e.Name.LocalName == "StackPanel")));

        var vertical = Rewritten("<StackPanel Spacing=\"8\"><Button/><Button/></StackPanel>");
        Assert.All(vertical.Descendants(Wpf + "Button"), b => Assert.Null(b.Attribute("Margin")));
    }

    [Theory]
    [InlineData("<Grid ColumnSpacing=\"10\"/>", "Grid")]
    [InlineData("<DockPanel HorizontalSpacing=\"4\"/>", "DockPanel")]
    [InlineData("<TextBlock LetterSpacing=\"1\"/>", "TextBlock")]
    [InlineData("<Button Theme=\"{StaticResource X}\"/>", "Button")]
    [InlineData("<ScrollViewer AllowAutoHide=\"False\"/>", "ScrollViewer")]
    [InlineData("<StackPanel Orientation=\"Horizontal\" Spacing=\"{StaticResource Gap}\"/>", "StackPanel")]
    public void Settings_wpf_does_not_have_are_not_modelled(string element, string local)
    {
        var doc = Rewritten(element);
        Assert.NotNull(ReasonOf(doc.Descendants().Single(e => e.Name.LocalName == local)));
    }

    [Fact]
    public void Zero_valued_avalonia_settings_change_nothing()
    {
        var doc = Rewritten("<Grid ColumnSpacing=\"0\"><TextBlock LetterSpacing=\"0\"/></Grid>");
        Assert.All(doc.Descendants(), e => Assert.Equal(Wpf, e.Name.Namespace));
    }

    [Fact]
    public void Font_uris_become_family_names()
    {
        var doc = Rewritten("<TextBlock FontFamily=\"avares://App/Assets/Fonts#Nunito, fonts:Inter#Inter, $Default\"/>");
        Assert.Equal("Nunito, Inter, $Default", (string?)doc.Descendants(Wpf + "TextBlock").Single().Attribute("FontFamily"));
    }

    // ── 專案的主題與樣式 ──

    private static AvaloniaProject Project(params (string Rel, string Xaml)[] files) =>
        AvaloniaProject.Collect(
            [.. files.Select(f => (XDocument.Parse(f.Xaml), f.Rel))],
            ChromeTable.AvaloniaFluent().ThemeResourceKeys);

    private static AvaloniaProject WithApp(string windowResources) =>
        Project(("App.axaml", FluentApp), ("Main.axaml", $"<Window {AvaNs}>{windowResources}</Window>"));

    [Fact]
    public void A_plain_fluent_app_blocks_nothing()
    {
        Assert.Null(WithApp("").ScopeReason("Main.axaml"));
        var doc = Rewritten("<Button Content=\"OK\"/>", WithApp(""));
        Assert.Contains(doc.Descendants(), e => e.Name == Wpf + "Button");
    }

    [Theory]
    [InlineData("<semi:SemiTheme xmlns:semi=\"https://irihi.tech/semi\"/>", "SemiTheme")]
    [InlineData("<SimpleTheme/>", "SimpleTheme")]
    [InlineData("<FluentTheme DensityStyle=\"Compact\"/>", "DensityStyle")]
    [InlineData("<FluentTheme/><StyleInclude Source=\"avares://Other/Styles.axaml\"/>", "not among the scanned files")]
    public void A_theme_other_than_plain_fluent_blocks_every_avalonia_element(string styles, string expected)
    {
        var p = Project(("App.axaml", $"<Application {AvaNs}><Application.Styles>{styles}</Application.Styles></Application>"));
        Assert.Contains(expected, p.ScopeReason("Main.axaml"));
        var doc = Rewritten("<Border><TextBlock Text=\"x\"/></Border>", p);
        Assert.All(doc.Descendants(), e => Assert.NotNull(ReasonOf(e)));
    }

    [Fact]
    public void No_application_file_means_the_theme_is_unknown()
    {
        Assert.Contains("App.axaml", Project(("Main.axaml", $"<Window {AvaNs}/>")).ScopeReason("Main.axaml"));
    }

    /// <summary>
    /// 主題的範圍是 App.axaml 所在的資料夾：一個 repo 裡別的 App 換了主題，不影響這個 App；
    /// 不在任何 App 底下的檔（函式庫）不知道被誰用 → 量不到。
    /// </summary>
    [Fact]
    public void A_theme_only_reaches_the_files_under_its_app()
    {
        var p = Project(
            ("samples/Fluent/App.axaml", FluentApp),
            ("samples/Simple/App.axaml", $"<Application {AvaNs}><Application.Styles><SimpleTheme/></Application.Styles></Application>"),
            ("samples/Simple/Views/Main.axaml", $"<Window {AvaNs}/>"));
        Assert.Null(p.ScopeReason("samples/Fluent/Views/Main.axaml"));
        Assert.Contains("SimpleTheme", p.ScopeReason("samples/Simple/Views/Main.axaml"));
        Assert.Contains("App.axaml", p.ScopeReason("src/Controls/Card.axaml"));
    }

    [Fact]
    public void A_style_only_reaches_the_files_under_its_app()
    {
        var p = Project(
            ("A/App.axaml", FluentApp),
            ("A/Main.axaml", $"<Window {AvaNs}><Window.Styles><Style Selector=\"Button\"><Setter Property=\"Padding\" Value=\"20\"/></Style></Window.Styles></Window>"),
            ("B/App.axaml", FluentApp));
        Assert.NotNull(ReasonOf(Rewritten("<Button/>", p, "A/Other.axaml").Descendants().Single(e => e.Name.LocalName == "Button")));
        Assert.Contains(Rewritten("<Button/>", p, "B/Main.axaml").Descendants(), e => e.Name == Wpf + "Button");
    }

    /// <summary>官方另外發的控制項套件（ColorPicker、DataGrid）的 Fluent 主題只管它們自己的控制項。</summary>
    [Fact]
    public void Official_control_package_themes_are_not_an_unknown_theme()
    {
        var p = Project(("App.axaml", $"<Application {AvaNs}><Application.Styles><FluentTheme/><StyleInclude Source=\"avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml\"/></Application.Styles></Application>"));
        Assert.Null(p.ScopeReason("Main.axaml"));
    }

    [Fact]
    public void Styles_included_from_a_scanned_file_are_fine()
    {
        var p = Project(
            ("App.axaml", $"<Application {AvaNs}><Application.Styles><FluentTheme/><StyleInclude Source=\"avares://Demo/Styles/Buttons.axaml\"/></Application.Styles></Application>"),
            ("Styles/Buttons.axaml", $"<Styles {AvaNs}/>"));
        Assert.Null(p.ScopeReason("Main.axaml"));
    }

    /// <summary>專案定義了 Fluent 範本讀的鍵：內距表量的數字就不是這個 App 的了。</summary>
    [Fact]
    public void Redefining_a_fluent_resource_key_blocks_everything()
    {
        Assert.Contains("ButtonPadding", ChromeTable.AvaloniaFluent().ThemeResourceKeys);
        Assert.Contains("ControlContentThemeFontSize", ChromeTable.AvaloniaFluent().ThemeResourceKeys);
        var p = WithApp("<Window.Resources><Thickness x:Key=\"ButtonPadding\">20</Thickness></Window.Resources>");
        Assert.Contains("ButtonPadding", p.ScopeReason("Main.axaml"));
    }

    /// <summary>
    /// 別人的 repo 不能把工作量放大成我們的：超長的選擇器、或逗號塞出來的大量規則，整個範圍改成量不到。
    /// ⚠ 方向是量不到，不是跳過那份樣式 —— 跳過的話它真的改的寬度就被當成沒改。
    /// </summary>
    [Fact]
    public void A_selector_too_long_to_read_blocks_the_scope()
    {
        var selector = "Button" + string.Concat(Enumerable.Repeat(" StackPanel", AvaloniaProject.MaxSelectorLength / 11 + 1));
        Assert.True(selector.Length > AvaloniaProject.MaxSelectorLength);
        var p = WithApp($"<Window.Styles><Style Selector=\"{selector}\"><Setter Property=\"Padding\" Value=\"1\"/></Style></Window.Styles>");
        Assert.Contains("longer than", p.ScopeReason("Main.axaml"));
        Assert.DoesNotContain("StackPanel StackPanel", p.ScopeReason("Main.axaml"));   // 原因句不抄那串選擇器
    }

    [Fact]
    public void Too_many_style_rules_block_the_scope()
    {
        // 每份樣式的選擇器都短（長度上限擋不到），規則靠份數湊
        var one = $"<Style Selector=\"{string.Join(",", Enumerable.Repeat("Button", 200))}\"><Setter Property=\"Padding\" Value=\"1\"/></Style>";
        var p = WithApp($"<Window.Styles>{string.Concat(Enumerable.Repeat(one, AvaloniaProject.MaxRules / 200 + 1))}</Window.Styles>");
        Assert.Contains($"more than {AvaloniaProject.MaxRules}", p.ScopeReason("Main.axaml"));
    }

    /// <summary>規則依型別分桶之後，訊息還是要講文件裡最前面的那一條（跟逐條比的時候一樣）。</summary>
    [Fact]
    public void The_earliest_matching_style_names_the_reason_whatever_its_bucket()
    {
        var p = WithApp("<Window.Styles><Style Selector=\".big\"><Setter Property=\"FontSize\" Value=\"30\"/></Style><Style Selector=\"Button\"><Setter Property=\"Padding\" Value=\"9\"/></Style></Window.Styles>");
        var doc = Rewritten("<StackPanel><Button Classes=\"big\"/><Button/></StackPanel>", p);
        var buttons = doc.Descendants().Where(e => e.Name.LocalName == "Button").Select(ReasonOf).ToList();
        Assert.Contains("FontSize", buttons[0]);
        Assert.Contains("Padding", buttons[1]);
    }

    [Fact]
    public void A_selector_just_under_the_limits_is_read_as_usual()
    {
        var p = WithApp("<Window.Styles><Style Selector=\"Button, ToggleButton\"><Setter Property=\"Padding\" Value=\"1\"/></Style></Window.Styles>");
        Assert.Null(p.ScopeReason("Main.axaml"));
    }

    [Fact]
    public void A_style_that_only_paints_blocks_nothing()
    {
        var p = WithApp("<Window.Styles><Style Selector=\"Button\"><Setter Property=\"Background\" Value=\"Red\"/><Setter Property=\"CornerRadius\" Value=\"4\"/></Style></Window.Styles>");
        var doc = Rewritten("<Button Content=\"OK\"/>", p);
        Assert.Contains(doc.Descendants(), e => e.Name == Wpf + "Button");
    }

    /// <summary>白名單以外的屬性一律當成會改寬度 —— 認不得的屬性不能當成沒影響。</summary>
    [Theory]
    [InlineData("Padding")]
    [InlineData("FontSize")]
    [InlineData("MinWidth")]
    [InlineData("Template")]
    [InlineData("SomeAttachedThing.Value")]
    public void A_style_that_changes_width_blocks_its_target(string property)
    {
        var p = WithApp($"<Window.Styles><Style Selector=\"Button\"><Setter Property=\"{property}\" Value=\"1\"/></Style></Window.Styles>");
        var doc = Rewritten("<StackPanel><Button/><ToggleButton/></StackPanel>", p);
        Assert.Contains(property, ReasonOf(doc.Descendants().Single(e => e.Name.LocalName == "Button")));
        Assert.Contains(doc.Descendants(), e => e.Name == Wpf + "ToggleButton");   // 型別選擇器比對確切的型別
    }

    [Fact]
    public void Class_selectors_only_block_elements_with_that_class()
    {
        var p = WithApp("<Window.Styles><Style Selector=\"TextBlock.h1\"><Setter Property=\"FontSize\" Value=\"24\"/></Style></Window.Styles>");
        var doc = Rewritten("<StackPanel><TextBlock Classes=\"h1 accent\"/><TextBlock/><TextBlock Classes=\"{Binding C}\"/><TextBlock Classes.h1=\"{Binding On}\"/></StackPanel>", p);
        var blocked = doc.Descendants().Where(e => e.Name.LocalName == "TextBlock").Select(e => ReasonOf(e) is not null).ToList();
        Assert.Equal([true, false, true, true], blocked);
    }

    [Fact]
    public void Template_selectors_block_the_templated_control()
    {
        var p = WithApp("<Window.Styles><Style Selector=\"Button /template/ ContentPresenter#PART_ContentPresenter\"><Setter Property=\"Padding\" Value=\"20\"/></Style></Window.Styles>");
        var doc = Rewritten("<Button/>", p);
        Assert.NotNull(ReasonOf(doc.Descendants().Single(e => e.Name.LocalName == "Button")));
    }

    /// <summary>字型會往下繼承：樣式設在容器上，裡面的字一起擋。內距不繼承。</summary>
    [Fact]
    public void Inherited_font_settings_block_descendants()
    {
        var font = WithApp("<Window.Styles><Style Selector=\"Border.card\"><Setter Property=\"FontSize\" Value=\"20\"/></Style></Window.Styles>");
        var doc = Rewritten("<StackPanel><Border Classes=\"card\"><StackPanel><TextBlock Text=\"in\"/></StackPanel></Border><TextBlock Text=\"out\"/></StackPanel>", font);
        var texts = doc.Descendants().Where(e => e.Name.LocalName == "TextBlock").ToDictionary(e => (string)e.Attribute("Text")!, e => ReasonOf(e) is not null);
        Assert.True(texts["in"]);
        Assert.False(texts["out"]);

        var padding = WithApp("<Window.Styles><Style Selector=\"Border.card\"><Setter Property=\"Padding\" Value=\"20\"/></Style></Window.Styles>");
        var doc2 = Rewritten("<Border Classes=\"card\"><TextBlock Text=\"in\"/></Border>", padding);
        Assert.Null(ReasonOf(doc2.Descendants().Single(e => e.Name.LocalName == "TextBlock")));
    }

    [Fact]
    public void Nested_styles_target_their_parent_selector()
    {
        var p = WithApp("<Window.Styles><Style Selector=\"Button\"><Style Selector=\"^:pointerover\"><Setter Property=\"Padding\" Value=\"20\"/></Style></Style></Window.Styles>");
        var doc = Rewritten("<StackPanel><Button/><CheckBox/></StackPanel>", p);
        Assert.NotNull(ReasonOf(doc.Descendants().Single(e => e.Name.LocalName == "Button")));
        Assert.Null(ReasonOf(doc.Descendants().Single(e => e.Name.LocalName == "CheckBox")));
    }

    [Fact]
    public void An_implicit_control_theme_blocks_that_control()
    {
        var p = WithApp("<Window.Resources><ControlTheme x:Key=\"{x:Type Button}\" TargetType=\"Button\"/></Window.Resources>");
        var doc = Rewritten("<StackPanel><Button/><RepeatButton/></StackPanel>", p);
        Assert.Contains("ControlTheme", ReasonOf(doc.Descendants().Single(e => e.Name.LocalName == "Button")));
        Assert.Null(ReasonOf(doc.Descendants().Single(e => e.Name.LocalName == "RepeatButton")));
    }

    [Fact]
    public void Comma_separated_selectors_block_each_alternative()
    {
        var p = WithApp("<Window.Styles><Style Selector=\"Button, CheckBox.big\"><Setter Property=\"FontSize\" Value=\"20\"/></Style></Window.Styles>");
        var doc = Rewritten("<StackPanel><Button/><CheckBox Classes=\"big\"/><CheckBox/></StackPanel>", p);
        var blocked = doc.Descendants().Where(e => e.Name.LocalName is "Button" or "CheckBox").Select(e => ReasonOf(e) is not null).ToList();
        Assert.Equal([true, true, false], blocked);
    }

    // ── 進位 ──

    [Fact]
    public void Avalonia_widths_round_up_to_whole_pixels()
    {
        Assert.Equal(34, TextMeasure.RoundUp(33.2, [1.0]));
        Assert.Equal(33, TextMeasure.RoundUp(33.0000000001, [1.0]));   // 浮點誤差不進位
        Assert.Equal(34, TextMeasure.RoundUp(33.2, [1.0, 1.25]));       // 1.25：ceil(41.5)/1.25 = 33.6 → 取 34
        Assert.Equal(33.6, TextMeasure.RoundUp(33.1, [1.25]), 6);

        var fonts = Fonts().ForAvalonia([], [1.0]);
        var lookup = fonts.Resolve(MonoFamily, 400, FontStyleKind.Normal, MonoFamily, "en-US");
        Assert.Equal(15, TextMeasure.Measure("abc", lookup, 10).WidthPx);   // 3 × 5 = 15（整數不動）
        Assert.Equal(13, TextMeasure.Measure("abcde", lookup, 5.1).WidthPx); // 12.75 → 13
    }

    /// <summary>Avalonia 的解析器不做 WPF 的複合字型後備：度量檔裡畫不出來的字就是量不到。</summary>
    [Fact]
    public void Avalonia_fonts_do_not_borrow_wpf_fallback()
    {
        var fonts = Fonts(Mono(cjk: false)).ForAvalonia([], [1.0]);
        var lookup = fonts.Resolve(MonoFamily, 400, FontStyleKind.Normal, MonoFamily, "en-US");
        Assert.False(TextMeasure.Measure("中文", lookup, 10).IsReliable);
    }

    [Fact]
    public void Inter_comes_with_the_avalonia_resolver()
    {
        var fonts = Fonts().ForAvalonia(MetricsFile.AvaloniaInter().ToMetrics(), [1.0]);
        var lookup = fonts.Resolve(null, 400, FontStyleKind.Normal, "Inter", "en-US");
        var m = TextMeasure.Measure("Cancel", lookup, 14);
        Assert.True(m.IsReliable);
        Assert.Equal(46, m.WidthPx);   // AvaloniaOracle：Inter 14 的 Cancel 排出來 46
    }

    // ── 掃描：兩趟併在一起 ──

    private static XamlScanner Scanner(bool avalonia)
    {
        var fonts = Fonts();
        var ava = avalonia
            ? new XamlScanner(ChromeTable.AvaloniaFluent().ForRewrittenAvalonia(),
                new ScanOptions { NativeDialect = "Avalonia", DefaultFontFamily = "Inter", DefaultFontSize = 14 },
                fonts.ForAvalonia(MetricsFile.AvaloniaInter().ToMetrics(), [1.0]))
            : null;
        return new XamlScanner(Chrome, new ScanOptions { DefaultFontFamily = MonoFamily, DefaultFontSize = MonoSize }, fonts) { Avalonia = ava };
    }

    private static readonly (string, string)[] Mixed =
    [
        ("App.axaml", FluentApp),
        ("Views/Main.axaml", $"<Window {AvaNs} Width=\"300\"><Button Width=\"80\" Content=\"A very long button label\"/></Window>"),
        ("Wpf/Old.xaml", $"<Window {Ns} xmlns:local=\"clr-namespace:Demo\" Width=\"300\"><Button Content=\"Old\"/></Window>"),
        ("Broken.axaml", "<Window xmlns=\"https://github.com/avaloniaui\"><Button"),
    ];

    [Fact]
    public void Without_the_avalonia_pass_avalonia_files_are_named_not_analysed()
    {
        var dir = TempProject(Mixed);
        try
        {
            var scan = Scanner(avalonia: false).Scan(dir);
            Assert.Equal(["Old"], scan.Sites.Select(s => s.Text));
            Assert.Equal(2, scan.ForeignFiles.Count(f => f.Dialect == "Avalonia"));
            Assert.Equal(1, scan.ParseErrors);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void With_the_avalonia_pass_both_frameworks_are_measured()
    {
        var dir = TempProject(Mixed);
        try
        {
            var scan = Scanner(avalonia: true).Scan(dir);
            Assert.Empty(scan.ForeignFiles);
            Assert.Equal(1, scan.ParseErrors);   // 一個壞掉的檔只算一次

            var ava = scan.Sites.Single(s => s.Text == "A very long button label");
            Assert.Equal("Avalonia", ava.Platform);
            Assert.Equal("Inter", ava.DefaultFontFamily);
            Assert.NotNull(ava.Fonts);
            Assert.Equal(14, ava.FontSize);
            Assert.Equal(WidthStatus.Known, ava.Width.Status);
            Assert.Equal(62, ava.Width.Px, 3);   // 80 − Button 的 18

            var wpf = scan.Sites.Single(s => s.Text == "Old");
            Assert.Equal("WPF", wpf.Platform);
            Assert.Null(wpf.Fonts);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 專案自己的 ResourceInclude 不是 WPF 意義的「外部佈景」：主題與引用由 AvaloniaProject 判，
    /// WPF 的佈景偵測不能在 Avalonia 那一趟跑（會印「宣告 chrome」那種在這裡不生效的建議）。
    /// </summary>
    [Fact]
    public void Avalonia_resource_includes_are_not_wpf_external_themes()
    {
        var dir = TempProject(
            ("App.axaml", $"<Application {AvaNs}><Application.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><MergeResourceInclude Source=\"/Res/Colors.axaml\"/></ResourceDictionary.MergedDictionaries></ResourceDictionary></Application.Resources><Application.Styles><FluentTheme/></Application.Styles></Application>"),
            ("Res/Colors.axaml", $"<ResourceDictionary {AvaNs}><SolidColorBrush x:Key=\"Accent\" Color=\"Red\"/></ResourceDictionary>"),
            ("Main.axaml", $"<Window {AvaNs} Width=\"300\"><Button Content=\"OK\"/></Window>"));
        try
        {
            var scan = Scanner(avalonia: true).Scan(dir);
            Assert.Empty(scan.ExternalThemes);
            Assert.Equal(WidthStatus.Known, scan.Sites.Single(s => s.Text == "OK").Width.Status);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>Avalonia 的字用自己的解析器量：WPF 的預設字型（這裡是 Mono）不能拿去量 Inter 的字。</summary>
    [Fact]
    public void Check_measures_avalonia_text_with_its_own_fonts()
    {
        var dir = TempProject(Mixed);
        try
        {
            var scan = Scanner(avalonia: true).Scan(dir);
            var fonts = Fonts();
            var budget = new BudgetAnalyzer(fonts, MonoFamily).Analyze(scan, "");
            var result = new CheckAnalyzer(fonts, MonoFamily, 0).Analyze(scan, budget, [], pseudo: false);
            var finding = Assert.Single(result.Findings, f => f.Text == "A very long button label");
            Assert.Equal(FitKind.Overflow, finding.Kind);
            // Inter 14 量出來 160 左右；Mono 10 是 120 —— 差這麼多，量錯字型一看就知道
            Assert.InRange(finding.ActualPx, 150, 175);
        }
        finally { Cleanup(dir); }
    }
}
