using System.Xml.Linq;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// 三套量過的 Avalonia 主題（FluentTheme、SimpleTheme、SemiTheme）：每個 App 依 App.axaml 套的那一套由一趟負責，
/// 一個檔只會被一趟量。內距表與字重由 prototype/AvaloniaOracle 量（<c>AVALONIA_ORACLE_THEME=simple|semi --layout</c>）；
/// 這裡守的是「哪一趟量哪個檔」、各趟用自己的表與字級、Semi 的按鈕用 600 畫字。
/// </summary>
public class AvaloniaThemesTests
{
    private const string AvaNs = "xmlns=\"https://github.com/avaloniaui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";
    private const string SemiNs = "xmlns:semi=\"https://irihi.tech/semi\"";
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static string App(string styles, string extraNs = "") =>
        $"<Application {AvaNs} {extraNs}><Application.Styles>{styles}</Application.Styles></Application>";

    private static string Window(string label) =>
        $"<Window {AvaNs} Width=\"300\"><Button Width=\"80\" Content=\"{label}\"/></Window>";

    /// <summary>跟 Pipeline 同一個形狀：Fluent 一趟（也負責主題不明的檔），Simple、Semi 各一趟。</summary>
    private static XamlScanner Scanner(string? semiBlocked = null)
    {
        var fonts = Fonts();
        var avaloniaFonts = fonts.ForAvalonia(MetricsFile.AvaloniaInter().ToMetrics(), [1.0]);
        XamlScanner Pass(ChromeTable table, string theme, double size, string? blocked) =>
            new(table.ForRewrittenAvalonia(), new ScanOptions
            {
                NativeDialect = "Avalonia",
                AvaloniaTheme = theme,
                AvaloniaThemeBlocked = blocked,
                DefaultFontFamily = "Inter",
                DefaultFontSize = size,
            }, avaloniaFonts);

        return new XamlScanner(Chrome, new ScanOptions { DefaultFontFamily = MonoFamily, DefaultFontSize = MonoSize }, fonts)
        {
            Avalonia = Pass(ChromeTable.AvaloniaFluent(), AvaloniaProject.FluentTheme, 14, null),
            AvaloniaThemes =
            [
                Pass(ChromeTable.AvaloniaSimple(), AvaloniaProject.SimpleTheme, 12, null),
                Pass(ChromeTable.AvaloniaSemi(), AvaloniaProject.SemiTheme, 14, semiBlocked),
            ],
        };
    }

    private static readonly (string, string)[] ThreeApps =
    [
        ("Fluent/App.axaml", App("<FluentTheme/>")),
        ("Fluent/Main.axaml", Window("Fluent label")),
        ("Simple/App.axaml", App("<SimpleTheme/>")),
        ("Simple/Main.axaml", Window("Simple label")),
        ("Semi/App.axaml", App("<semi:SemiTheme/>", SemiNs)),
        ("Semi/Main.axaml", Window("Semi label")),
        ("Library/Control.axaml", Window("Library label")),
    ];

    [Fact]
    public void Each_app_is_measured_by_its_own_theme_once()
    {
        var dir = TempProject(ThreeApps);
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.Empty(scan.ForeignFiles);
            Assert.Equal(4, scan.Sites.Count);   // 一個檔只被一趟量：沒有重複的位置

            TextSite Site(string text) => scan.Sites.Single(s => s.Text == text);

            // 80 − 各自表裡的 Button 內距（Fluent 18、Simple 10、Semi 26）
            Assert.Equal(62, Site("Fluent label").Width.Px, 3);
            Assert.Equal(70, Site("Simple label").Width.Px, 3);
            Assert.Equal(54, Site("Semi label").Width.Px, 3);

            // SimpleTheme 的預設字級是 12，另外兩套 14
            Assert.Equal(14, Site("Fluent label").FontSize);
            Assert.Equal(12, Site("Simple label").FontSize);
            Assert.Equal(14, Site("Semi label").FontSize);
            Assert.All(scan.Sites, s => Assert.Equal("Avalonia", s.Platform));

            // 不在任何 App 底下的檔（函式庫）照舊歸 Fluent 那一趟、量不到
            Assert.NotEqual(WidthStatus.Known, Site("Library label").Width.Status);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 量過、確定靜態量不了的兩套主題：說出真正的原因（字型跟著 Windows 走、字型混用），不是「認不得這套主題」。
    /// ⚠ Suki 疊在 FluentTheme 上：只看 FluentTheme 的話這個 App 會照 Fluent 的表量 —— 那是另一套外觀。
    /// </summary>
    [Fact]
    public void FluentAvalonia_and_Suki_are_named_with_the_reason_they_cannot_be_measured()
    {
        var dir = TempProject(
            ("Fa/App.axaml", App("<sty:FluentAvaloniaTheme PreferSystemTheme=\"True\"/>", "xmlns:sty=\"using:FluentAvalonia.Styling\"")),
            ("Fa/Main.axaml", Window("Fa label")),
            ("Suki/App.axaml", App("<FluentTheme/><suki:SukiTheme ThemeColor=\"Blue\"/>", "xmlns:suki=\"https://github.com/kikipoulet/SukiUI\"")),
            ("Suki/Main.axaml", Window("Suki label")));
        try
        {
            var scan = Scanner().Scan(dir);
            var fa = scan.Sites.Single(s => s.Text == "Fa label");
            var suki = scan.Sites.Single(s => s.Text == "Suki label");
            Assert.NotEqual(WidthStatus.Known, fa.Width.Status);
            Assert.NotEqual(WidthStatus.Known, suki.Width.Status);
            Assert.Contains("asks Windows for the system font", fa.Width.Reason);
            Assert.Contains("bundled Quicksand font", suki.Width.Reason);
            Assert.DoesNotContain("applies none of", fa.Width.Reason);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// SukiUI 的示範 App 先引用 AvaloniaEdit 的樣式、後面才套 SukiTheme：第一版報的是前者，
    /// 看起來像修掉那個引用就量得到。量不了的主題要排在最前面。
    /// </summary>
    [Fact]
    public void An_unmeasurable_theme_is_reported_before_an_earlier_blocker()
    {
        var dir = TempProject(
            ("Suki/App.axaml", App("<StyleInclude Source=\"avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml\"/><FluentTheme/><suki:SukiTheme ThemeColor=\"Blue\"/>", "xmlns:suki=\"https://github.com/kikipoulet/SukiUI\"")),
            ("Suki/Main.axaml", Window("Suki label")));
        try
        {
            var suki = Scanner().Scan(dir).Sites.Single(s => s.Text == "Suki label");
            Assert.NotEqual(WidthStatus.Known, suki.Width.Status);
            Assert.Contains("bundled Quicksand font", suki.Width.Reason);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>同名的類別在別的命名空間不是那套主題：照舊是「認不得」。</summary>
    [Fact]
    public void A_theme_class_of_the_same_name_elsewhere_is_not_recognised()
    {
        Assert.Null(AvaloniaProject.UnmeasurableTheme(XName.Get("SukiTheme", "clr-namespace:MyApp.Themes")));
        Assert.Null(AvaloniaProject.UnmeasurableTheme(XName.Get("FluentAvaloniaTheme", "using:MyApp")));
        Assert.NotNull(AvaloniaProject.UnmeasurableTheme(XName.Get("FluentAvaloniaTheme", "clr-namespace:FluentAvalonia.Styling;assembly=FluentAvalonia")));
    }

    /// <summary>SemiTheme 的按鈕家族用 SemiBold 畫字（AvaloniaOracle <c>--fonts</c>）；照 400 量會量窄、漏報。</summary>
    [Fact]
    public void Semi_buttons_are_measured_in_semibold()
    {
        var dir = TempProject(ThreeApps);
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.Equal(600, scan.Sites.Single(s => s.Text == "Semi label").FontWeight);
            Assert.Equal(400, scan.Sites.Single(s => s.Text == "Fluent label").FontWeight);
            Assert.Equal(400, scan.Sites.Single(s => s.Text == "Simple label").FontWeight);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void Only_semi_draws_buttons_in_another_weight()
    {
        Assert.Empty(ChromeTable.AvaloniaFluent().FontWeights);
        Assert.Empty(ChromeTable.AvaloniaSimple().FontWeights);
        var semi = ChromeTable.AvaloniaSemi().FontWeights;
        Assert.Equal(["Button", "RepeatButton", "ToggleButton"], semi.Keys.Order(StringComparer.Ordinal));
        Assert.All(semi.Values, w => Assert.Equal(600, w));
        // 改寫用的表（ForRewrittenAvalonia）要帶著它，不然掃描那一趟拿不到
        Assert.Equal(semi, ChromeTable.AvaloniaSemi().ForRewrittenAvalonia().FontWeights);
    }

    /// <summary>主題的字重是樣式的 Setter：本地寫的蓋得過它（<c>--fonts</c> 的 local 那一列），容器繼承下來的蓋不過。</summary>
    [Theory]
    [InlineData("<Button Content=\"x\"/>", "SemiBold")]
    [InlineData("<Button FontWeight=\"Light\" Content=\"x\"/>", "Light")]
    [InlineData("<Button TextElement.FontWeight=\"Light\" Content=\"x\"/>", null)]
    [InlineData("<Button Content=\"x\"><Button.FontWeight>Light</Button.FontWeight></Button>", null)]
    [InlineData("<StackPanel TextElement.FontWeight=\"Light\"><Button Content=\"x\"/></StackPanel>", "SemiBold")]
    public void The_theme_weight_fills_in_only_where_the_button_sets_none(string body, string? expected)
    {
        var doc = XDocument.Parse($"<Window {AvaNs}>{body}</Window>", LoadOptions.PreserveWhitespace);
        AvaloniaRewrite.Rewrite(doc, themeWeights: ChromeTable.AvaloniaSemi().FontWeights);
        Assert.Equal(expected, (string?)doc.Descendants(Wpf + "Button").Single().Attribute("FontWeight"));
    }

    [Fact]
    public void Without_theme_weights_nothing_is_added()
    {
        var doc = XDocument.Parse($"<Window {AvaNs}><Button Content=\"x\"/></Window>");
        AvaloniaRewrite.Rewrite(doc);
        Assert.Null(doc.Descendants(Wpf + "Button").Single().Attribute("FontWeight"));
    }

    /// <summary>Semi 宣告的字型不是 Inter 時那一趟擋住，原因照實講（不是「主題沒量過」）。</summary>
    [Fact]
    public void A_blocked_semi_pass_names_why()
    {
        var dir = TempProject(ThreeApps);
        try
        {
            var scan = Scanner(semiBlocked: "SemiTheme draws with its own font list").Scan(dir);
            var semi = scan.Sites.Single(s => s.Text == "Semi label");
            Assert.NotEqual(WidthStatus.Known, semi.Width.Status);
            Assert.Contains("own font list", semi.Width.Reason);
            Assert.Equal(WidthStatus.Known, scan.Sites.Single(s => s.Text == "Simple label").Width.Status);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>Semi 家族的附屬主題（量過，表逐格相同）擺在一起照樣歸 Semi 那一趟。</summary>
    [Fact]
    public void Semi_companions_stay_with_the_semi_pass()
    {
        var dir = TempProject(
            ("App.axaml", App("<semi:SemiTheme/><semi:SemiPopupAnimations/><semi:UrsaSemiTheme Locale=\"zh-CN\"/>", SemiNs)),
            ("Main.axaml", Window("Semi label")));
        try
        {
            var site = Assert.Single(Scanner().Scan(dir).Sites);
            Assert.Equal(54, site.Width.Px, 3);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// Semi 的表用的資源鍵是三個量過的版本（12.0.1、12.1.0.1、12.2.0）的聯集：專案定義了只在舊版才有的鍵，一樣改掉內距。
    /// </summary>
    [Fact]
    public void Semi_keys_cover_the_older_versions_too()
    {
        var keys = ChromeTable.AvaloniaSemi().ThemeResourceKeys;
        Assert.Contains("ExpanderContentMargin", keys);          // 只在 12.0.1
        Assert.Contains("ButtonSpinnerButtonGroupMargin", keys); // 只在 12.2.0
    }

    /// <summary>UrsaSemiTheme 會改 Ursa 自己的 ToolBar／ButtonGroup 裡的按鈕（XamlA11y 的 --styles 傾印）：那幾個量不到，外面的照量。</summary>
    [Fact]
    public void Buttons_inside_an_ursa_toolbar_are_blocked()
    {
        var dir = TempProject(
            ("App.axaml", App("<semi:SemiTheme/><semi:UrsaSemiTheme/>", SemiNs)),
            ("Main.axaml", $"<Window {AvaNs} xmlns:u=\"https://irihi.tech/ursa\" Width=\"300\"><StackPanel><u:ToolBar><Button Width=\"80\" Content=\"In bar\"/></u:ToolBar><Button Width=\"80\" Content=\"Outside\"/></StackPanel></Window>"));
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.Contains("UrsaSemiTheme restyles", scan.Sites.Single(s => s.Text == "In bar").Width.Reason);
            Assert.Equal(54, scan.Sites.Single(s => s.Text == "Outside").Width.Px, 3);
        }
        finally { Cleanup(dir); }
    }
}
