using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// XamlFit 量 UWP 的檔：專案檔說是 UWP，App.xaml 決定用哪一套樣式（系統的 Windows.UI.Xaml、WinUI 2.7、WinUI 2.8），
/// 一套一趟、各自的內距表（prototype/UwpOracle 在真的 Windows.UI.Xaml 裡量的，--layout 三套都 0 高估）。
/// 量不了的那幾種要照樣點名、方言名講原因 —— 不能退回別的表去量。
/// </summary>
public class UwpMeasureTests
{
    private const string WinNs = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:local=\"using:Demo\"";

    private static XamlScanner Scanner()
    {
        var fonts = Fonts();
        XamlScanner Pass(ChromeTable table, string dialect) => new(table,
            new ScanOptions { NativeDialect = dialect, DefaultFontFamily = MonoFamily, DefaultFontSize = 14, DefaultFontPinned = true },
            fonts.ForWinUi([1.0]));
        return new XamlScanner(Chrome, new ScanOptions { DefaultFontFamily = MonoFamily, DefaultFontSize = MonoSize }, fonts)
        {
            WinUi = Pass(ChromeTable.WinUi(), XamlScanner.WinUi3Dialect),
            Uwp =
            [
                Pass(ChromeTable.UwpSystem(), XamlScanner.UwpSystemDialect),
                Pass(ChromeTable.UwpWinUi27(), XamlScanner.UwpWinUi27Dialect),
                Pass(ChromeTable.UwpWinUi28(), XamlScanner.UwpWinUi28Dialect),
            ],
        };
    }

    private static string UwpProject(string items = "") =>
        $"<Project><PropertyGroup><TargetPlatformIdentifier>UAP</TargetPlatformIdentifier></PropertyGroup><ItemGroup>{items}</ItemGroup></Project>";

    private static string WinUi2Ref(string version) => $"<PackageReference Include=\"Microsoft.UI.Xaml\" Version=\"{version}\" />";

    private static string App(string resources = "") =>
        $"<Application {WinNs} xmlns:muxc=\"using:Microsoft.UI.Xaml.Controls\" x:Class=\"Demo.App\"><Application.Resources>{resources}</Application.Resources></Application>";

    private const string Xcr = "<muxc:XamlControlsResources/>";

    private static readonly string Page =
        $"<Page {WinNs}><StackPanel><Button Width=\"80\" Content=\"Save\"/><HyperlinkButton Width=\"100\" Content=\"Row\"/></StackPanel></Page>";

    private static (string, string)[] AppProject(string project, string? app) =>
        app is null
            ? [("App/App.csproj", project), ("App/MainPage.xaml", Page)]
            : [("App/App.csproj", project), ("App/App.xaml", app), ("App/MainPage.xaml", Page)];

    /// <summary>
    /// 系統樣式與 WinUI 2 的 Button（20 對 24：系統的內距 8,4,8,5、邊框 2）、HyperlinkButton（0 對 24）不一樣，量錯一套就會在這裡露出來。
    /// ⚠ 2.7 與 2.8 只差 ListViewItem，而 WinUI 的改寫還不量 ListViewItem（WinUiRewrite.Modelled 沒有它）——
    /// 所以兩者在版面上目前分不出來，差別只在表上（<see cref="The_three_tables_differ_where_measured"/>）。
    /// </summary>
    [Theory]
    [InlineData("", "", XamlScanner.UwpSystemDialect, 60, 100)]
    [InlineData("2.7.3", Xcr, XamlScanner.UwpWinUi27Dialect, 56, 76)]
    [InlineData("2.8.6", Xcr, XamlScanner.UwpWinUi28Dialect, 56, 76)]
    public void Each_style_set_is_measured_with_its_own_table(string version, string resources, string dialect, double button, double item)
    {
        var dir = TempProject(AppProject(UwpProject(version == "" ? "" : WinUi2Ref(version)), App(resources)));
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.Empty(scan.ForeignFiles);
            var save = scan.Sites.Single(s => s.Text == "Save");
            Assert.Equal(dialect, save.Platform);
            Assert.Equal(14, save.FontSize);
            Assert.Equal(WidthStatus.Known, save.Width.Status);
            Assert.Equal(button, save.Width.Px, 3);
            var row = scan.Sites.Single(s => s.Text == "Row");
            Assert.True(row.Width.Status == WidthStatus.Known, $"{row.Width.Status}: {row.Width}");
            Assert.Equal(item, row.Width.Px, 3);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// XamlControlsResources 常寫在 MergedDictionaries 裡（語料的 stylophone 就是），版本也常寫成子元素或中央套件管理。
    /// </summary>
    [Fact]
    public void Winui2_is_found_inside_merged_dictionaries_and_central_versions()
    {
        var dir = TempProject(
            ("Directory.Packages.props", "<Project><ItemGroup><PackageVersion Include=\"Microsoft.UI.Xaml\" Version=\"2.8.7\" /></ItemGroup></Project>"),
            ("App/App.csproj", UwpProject("<PackageReference Include=\"Microsoft.UI.Xaml\" />")),
            ("App/App.xaml", App($"<ResourceDictionary><ResourceDictionary.MergedDictionaries>{Xcr}</ResourceDictionary.MergedDictionaries></ResourceDictionary>")),
            ("App/MainPage.xaml", Page));
        try
        {
            Assert.Equal(XamlScanner.UwpWinUi28Dialect, Scanner().Scan(dir).Sites.Single(s => s.Text == "Save").Platform);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void A_version_written_as_a_child_element_counts()
    {
        var dir = TempProject(AppProject(UwpProject("<PackageReference Include=\"Microsoft.UI.Xaml\"><Version>2.7.0</Version></PackageReference>"), App(Xcr)));
        try
        {
            Assert.Equal(XamlScanner.UwpWinUi27Dialect, Scanner().Scan(dir).Sites.Single(s => s.Text == "Save").Platform);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 量不了的：照樣點名、方言名講原因，一個位置都不量。⚠ 第三種最容易做錯：參考了 WinUI 2、App.xaml 卻沒合併 ——
    /// 可能在程式碼裡合併，照系統樣式量的話 Button 少扣 4 px，錯在「裝得下」那一邊。
    /// </summary>
    [Theory]
    [InlineData("2.6.1", Xcr, "UWP + WinUI 2.6 (not measured)")]
    [InlineData("2.8.6", "<muxc:XamlControlsResources ControlsResourcesVersion=\"Version1\"/>", "UWP + WinUI 2 (ControlsResourcesVersion=Version1: not measured)")]
    [InlineData("2.8.6", "", "UWP (references Microsoft.UI.Xaml but App.xaml merges no XamlControlsResources: styles unknown)")]
    [InlineData("$(WinUIVersion)", Xcr, "UWP + WinUI 2 (version not readable from the project: not measured)")]
    [InlineData("", Xcr, "UWP + WinUI 2 (version not readable from the project: not measured)")]
    public void Style_sets_that_were_not_measured_are_named_with_the_reason(string version, string resources, string dialect)
    {
        var dir = TempProject(AppProject(UwpProject(version == "" ? "" : WinUi2Ref(version)), App(resources)));
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.DoesNotContain(scan.Sites, s => s.Text is "Save" or "Row");
            Assert.All(scan.ForeignFiles, f => Assert.Equal(dialect, f.Dialect));
            Assert.Equal(2, scan.ForeignFiles.Count);   // App.xaml 與 MainPage.xaml
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 專案檔是被掃的 repo 的檔案：ApplicationDefinition 指到掃描根外面（往上跳、絕對路徑、UNC —— Windows 讀 UNC 會送出 NTLM 認證）
    /// 一律不碰檔案系統，點名「在掃描範圍外」。
    /// </summary>
    [Theory]
    [InlineData("..\\..\\Outside\\App.xaml")]
    [InlineData("C:\\Windows\\App.xaml")]
    [InlineData("\\\\server\\share\\App.xaml")]
    [InlineData("/etc/App.xaml")]
    public void An_app_definition_outside_the_scanned_folder_is_not_read(string include)
    {
        var dir = TempProject(AppProject(UwpProject($"<ApplicationDefinition Include=\"{include}\" />"), App()));
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.DoesNotContain(scan.Sites, s => s.Text == "Save");
            Assert.All(scan.ForeignFiles, f => Assert.Equal("UWP (App.xaml is outside the scanned folder: styles unknown)", f.Dialect));
        }
        finally { Cleanup(dir); }
    }

    /// <summary>
    /// 字面上在掃描根底下、實體卻是連結（指到 repo 外面，或 FIFO 這種讀不完的東西）：從根往下哪一層是連結都不讀。
    /// 這裡是**上一層資料夾**是連結的那一種 —— 只看檔案本身是不是連結的話，這一案會被讀進去。
    /// </summary>
    [LinkFact]
    public void An_app_reached_through_a_linked_folder_is_not_read()
    {
        var outside = TempProject(("Real/App.xaml", App(Xcr)));
        var dir = TempProject(("App/App.csproj", UwpProject(WinUi2Ref("2.8.6") + "<ApplicationDefinition Include=\"Linked\\App.xaml\" />")),
            ("App/MainPage.xaml", Page));
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(dir, "App", "Linked"), Path.Combine(outside, "Real"));
            var scan = Scanner().Scan(dir);
            Assert.DoesNotContain(scan.Sites, s => s.Text == "Save");
            Assert.All(scan.ForeignFiles, f => Assert.Equal("UWP (App.xaml is reached through a link: styles unknown)", f.Dialect));
        }
        finally { Cleanup(dir); Cleanup(outside); }
    }

    /// <summary>這台機器建得了符號連結才跑（Windows 要開發人員模式）。GitHub 的 Linux／macOS runner 一定建得了：在那裡不略過。</summary>
    public sealed class LinkFactAttribute : FactAttribute
    {
        public LinkFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && !OperatingSystem.IsWindows()) return;
            var probe = Path.Combine(Path.GetTempPath(), "xamlfit-linkprobe-" + Guid.NewGuid().ToString("N"));
            try { Directory.CreateSymbolicLink(probe, Path.GetTempPath()); Directory.Delete(probe); }
            catch (Exception) { Skip = "this machine cannot create symbolic links; GitHub's Linux and macOS runners can, so CI runs this"; }
        }
    }

    /// <summary>方言名會印到主控台與 CI 紀錄：App.xaml 的屬性值不能原樣放進去（`::` 開頭的一行在 GitHub Actions 是指令）。</summary>
    [Fact]
    public void An_unknown_controls_resources_version_is_not_echoed()
    {
        var dir = TempProject(AppProject(UwpProject(WinUi2Ref("2.8.6")),
            App("<muxc:XamlControlsResources ControlsResourcesVersion=\"&#10;::error::x\"/>")));
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.All(scan.ForeignFiles, f =>
            {
                Assert.Equal("UWP + WinUI 2 (ControlsResourcesVersion is not Version2: not measured)", f.Dialect);
                Assert.DoesNotContain("::", f.Dialect);
            });
        }
        finally { Cleanup(dir); }
    }

    /// <summary>類別庫（沒有 App.xaml）不知道被哪個 App 用、用哪一套樣式。</summary>
    [Fact]
    public void A_library_without_an_app_is_named_not_guessed()
    {
        var dir = TempProject(AppProject(UwpProject(WinUi2Ref("2.8.6")), app: null));
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.DoesNotContain(scan.Sites, s => s.Text == "Save");
            Assert.Equal("UWP (no App.xaml next to the project: styles unknown)", Assert.Single(scan.ForeignFiles).Dialect);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>.NET 的 UWP（UseUwp）也是 Windows.UI.Xaml；WinUI 3 專案不受影響。</summary>
    [Fact]
    public void Dotnet_uwp_counts_and_winui3_stays_winui3()
    {
        var dir = TempProject(
            ("Uwp/Uwp.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseUwp>true</UseUwp></PropertyGroup></Project>"),
            ("Uwp/App.xaml", App()),
            ("Uwp/MainPage.xaml", $"<Page {WinNs}><Button Width=\"80\" Content=\"Uwp\"/></Page>"),
            ("Win/Win.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseWinUI>true</UseWinUI></PropertyGroup></Project>"),
            ("Win/MainPage.xaml", $"<Page {WinNs}><Button Width=\"80\" Content=\"Win\"/></Page>"));
        try
        {
            var scan = Scanner().Scan(dir);
            Assert.Equal(XamlScanner.UwpSystemDialect, scan.Sites.Single(s => s.Text == "Uwp").Platform);
            Assert.Equal(60, scan.Sites.Single(s => s.Text == "Uwp").Width.Px, 3);
            Assert.Equal(XamlScanner.WinUi3Dialect, scan.Sites.Single(s => s.Text == "Win").Platform);
            Assert.Equal(56, scan.Sites.Single(s => s.Text == "Win").Width.Px, 3);
        }
        finally { Cleanup(dir); }
    }

    /// <summary>三張表互相不一樣，也都不是 WinUI 3 那張（DropDownButton、SplitButton 跟 WinUI 3 差 2 與 6）。</summary>
    [Fact]
    public void The_three_tables_differ_where_measured()
    {
        double W(ChromeTable t, string name) => t.Lookup(System.Xml.Linq.XName.Get(name, Wpf)).Chrome;
        Assert.Equal(20, W(ChromeTable.UwpSystem(), "Button"));
        Assert.Equal(24, W(ChromeTable.UwpWinUi27(), "Button"));
        Assert.Equal(24, W(ChromeTable.UwpWinUi27(), "ListViewItem"));
        Assert.Equal(28, W(ChromeTable.UwpWinUi28(), "ListViewItem"));
        Assert.Equal(42, W(ChromeTable.UwpWinUi28(), "DropDownButton"));
        Assert.Equal(44, W(ChromeTable.WinUi(), "DropDownButton"));
        Assert.Equal("UWP", ChromeTable.UwpSystem().Platform);
    }

    private const string Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
}
