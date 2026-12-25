using System.Diagnostics;
using System.Xml.Linq;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// 掃描器在惡意（或只是很大）的輸入上不能爆炸、不能當掉。每個成長測試都是「舊版要跑很久的大小」加一個時間上限，
/// 同時確認答案跟小輸入一樣（或是說明了原因的「量不到」）。
/// </summary>
public class ScannerGrowthTests
{
    private static ScanResult Scan(ScanOptions? options, params (string Path, string Content)[] files)
    {
        var dir = TempProject(files);
        try
        {
            return new XamlScanner(Chrome, options ?? new ScanOptions { DefaultFontFamily = MonoFamily, DefaultFontSize = MonoSize }, Fonts())
                .Scan(dir);
        }
        finally { Cleanup(dir); }
    }

    private static ScanResult Scan(params (string Path, string Content)[] files) => Scan(null, files);

    // ───────────────────────── xamlfit-ignore（F13） ─────────────────────────

    [Fact]
    public void Many_comments_before_an_element_do_not_make_the_ignore_lookup_quadratic()
    {
        // ⚠ 資安稽核 F13：XNode.PreviousNode 每一步都從父元素的第一個子節點走起。
        //   元素前面二十萬個註解：舊版是二十萬的平方次指標移動
        const int comments = 200_000;
        var doc = XDocument.Parse($"<Grid {Ns}><!-- xamlfit-ignore: far away -->" + string.Concat(Enumerable.Repeat("<!---->", comments))
                                  + "<TextBlock Text=\"a\"/></Grid>");
        var target = doc.Root!.Elements().Single();

        var watch = Stopwatch.StartNew();
        Assert.Equal("far away", XamlScanner.IgnoreReason(target));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Many_siblings_do_not_make_the_ignore_lookup_quadratic()
    {
        // 二十萬個兄弟元素各問一次：舊版每次都從第一個兄弟走到自己
        const int siblings = 200_000;
        var doc = XDocument.Parse($"<Grid {Ns}>" + string.Concat(Enumerable.Repeat("<TextBlock Text=\"a\"/>", siblings))
                                  + "<!-- xamlfit-ignore: the last one --><TextBlock Text=\"b\"/></Grid>");
        var all = doc.Root!.Elements().ToList();

        var watch = Stopwatch.StartNew();
        var reasons = all.Select(XamlScanner.IgnoreReason).ToList();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal(siblings, reasons.Count(r => r is null));
        Assert.Equal("the last one", reasons[^1]);
    }

    [Theory]
    [InlineData("<!-- xamlfit-ignore: why --><!-- xamlcontrast-ignore: other -->", "why")]
    [InlineData("<!-- xamlfit-ignore: why --><!-- <TextBlock/> -->", "")]
    [InlineData("<!-- xamlfit-ignore: why -->text", "")]
    [InlineData("<!-- xamlfit-ignore: why --><Border/>", null)]
    [InlineData("<!-- xamlfit-ignore -->", "")]
    [InlineData("", null)]
    public void The_ignore_rules_are_the_same_in_a_large_container(string before, string? expected)
    {
        // 大容器走另一條路（一次算完整個容器），規則要跟小容器一模一樣
        foreach (var padding in new[] { 0, 500 })
        {
            var doc = XDocument.Parse($"<Grid {Ns}>" + string.Concat(Enumerable.Repeat("<Border/>", padding))
                                      + before + "<TextBlock x:Name=\"probe\"/></Grid>");
            Assert.Equal(expected, XamlScanner.IgnoreReason(Probe(doc)));
        }
    }

    [Fact]
    public void The_ignore_lookup_follows_edits_to_a_large_container()
    {
        var doc = XDocument.Parse($"<Grid {Ns}>" + string.Concat(Enumerable.Repeat("<Border/>", 500)) + "<TextBlock x:Name=\"probe\"/></Grid>");
        var probe = Probe(doc);
        Assert.Null(XamlScanner.IgnoreReason(probe));
        probe.AddBeforeSelf(new XComment(" xamlfit-ignore: added later "));
        Assert.Equal("added later", XamlScanner.IgnoreReason(probe));
    }

    // ───────────────────────── 同一行的 Run（F25） ─────────────────────────

    [Fact]
    public void Many_runs_on_one_line_are_measured_once_each()
    {
        // ⚠ 資安稽核 F25：每個 Run 都把同一行前面的 Run 全部重量一次，每次量又把所有兄弟掃過一遍：Run 數的三次方
        const int runs = 600;
        var xaml = $"<Window {Ns} Width=\"800\"><TextBlock Width=\"100\">" + string.Concat(Enumerable.Repeat("<Run Text=\"a\"/>", runs))
                   + "</TextBlock></Window>";

        var watch = Stopwatch.StartNew();
        var scan = Scan(("Main.xaml", xaml));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");

        // 每個 "a" 5 px，前面的 Run 依序扣掉（跟只有幾個 Run 時一樣）
        var sites = scan.Sites.Where(s => s.Text == "a").ToList();
        Assert.Equal(runs, sites.Count);
        for (var i = 0; i < 25; i++)
        {
            Assert.Equal(WidthStatus.Known, sites[i].Width.Status);
            Assert.Equal(Math.Max(0, 100 - 5 * i), sites[i].Width.Px, 3);
        }
    }

    // ───────────────────────── 宿主鏈（F50） ─────────────────────────

    private const string Views = "xmlns:v=\"clr-namespace:App.Views\"";

    private const string DeepControl = "<TextBlock Width=\"100\" Text=\"Deep\"/>";

    /// <summary>C0 有一個文字位置；Ck 放 C(k-1)；視窗（FontSize=20）放最外層的那一個。
    /// 回傳 C0 裡那個 TextBlock 從宿主鏈繼承到的 FontSize。</summary>
    private static Resolved InheritedThroughChain(int length)
    {
        var c0 = $"<UserControl {Ns} {Views} x:Class=\"App.Views.C0\">{DeepControl}</UserControl>";
        var files = new List<(string, string)>
        {
            ("Main.xaml", $"<Window {Ns} {Views} Width=\"400\" FontSize=\"20\"><v:C{length - 1}/></Window>"),
            ("C0.xaml", c0),
        };
        for (var k = 1; k < length; k++)
            files.Add(($"C{k}.xaml", $"<UserControl {Ns} {Views} x:Class=\"App.Views.C{k}\"><v:C{k - 1}/></UserControl>"));

        var dir = TempProject([.. files]);
        try
        {
            // 版面那一邊（WidthResolver.ViaPlacements）只找 6 層，所以文字位置的寬度早就是量不到；這裡直接問字型的宿主鏈
            var scanner = new XamlScanner(Chrome, new ScanOptions { DefaultFontFamily = MonoFamily, DefaultFontSize = MonoSize }, Fonts());
            scanner.Scan(dir);
            var doc = XDocument.Parse(c0);
            doc.AddAnnotation(new SourceFile("C0.xaml"));
            return scanner.Styles.InheritedFromHost!(doc.Root!.Elements().Single(), "FontSize");
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void A_long_but_legal_hosting_chain_still_gives_the_window_font()
    {
        Assert.Equal("20", InheritedThroughChain(XamlScanner.MaxHostingDepth).Value);
    }

    [Fact]
    public void A_hosting_chain_past_the_limit_is_unknown_not_a_stack_overflow()
    {
        // ⚠ 資安稽核 F50：一個 UserControl 放一個 UserControl，每一層遞迴一次、沒有上限 → 幾千層就把堆疊用完，整支工具死掉。
        //   這裡只比上限多幾層（舊版不會當掉，只會答錯 —— 測試失敗而不是測試程序死掉）
        var r = InheritedThroughChain(XamlScanner.MaxHostingDepth + 5);
        Assert.Equal(ResolveKind.Unreadable, r.Kind);
        Assert.Contains("hosting chain", r.Why);
    }

    // ───────────────────────── TemplateBinding 的屬性名（F39） ─────────────────────────

    [Fact]
    public void A_template_binding_to_an_illegal_name_does_not_crash_the_scan()
    {
        // ⚠ 資安稽核 F39：{TemplateBinding 1x} → XName 例外，整支工具當掉、不出報告
        var scan = Scan(("Main.xaml", $"""
            <Window {Ns} Width="400">
              <Button Content="Save" Width="120">
                <Button.Template><ControlTemplate TargetType="Button"><Border Tag="{"{TemplateBinding 1x}"}"><ContentPresenter/></Border></ControlTemplate></Button.Template>
              </Button>
            </Window>
            """));
        Assert.Single(scan.Sites, s => s.Text == "Save");
    }

    // ───────────────────────── 字型讀不出來的原因（F46） ─────────────────────────

    [Fact]
    public void A_huge_unreadable_font_value_is_clipped_in_the_reason()
    {
        // ⚠ 資安稽核 F46：容器上一個 100 KB 的 FontSize，每個繼承它的位置都把整串值複製進自己的原因
        var junk = new string('x', 100_000);
        var site = Scan(("Main.xaml", $"<Window {Ns} Width=\"400\" FontSize=\"{junk}\"><TextBlock Width=\"100\" Text=\"a\"/></Window>"))
            .Sites.Single();
        Assert.Equal(WidthStatus.Unmeasurable, site.Width.Status);
        Assert.StartsWith("FontSize=\"xxxx", site.Width.Reason);
        Assert.True(site.Width.Reason.Length < 1_000, $"reason is {site.Width.Reason.Length} characters");
    }

    [Fact]
    public void A_normal_unreadable_font_value_keeps_its_reason()
    {
        var site = Scan(("Main.xaml", $"<Window {Ns} Width=\"400\" FontSize=\"big\"><TextBlock Width=\"100\" Text=\"a\"/></Window>"))
            .Sites.Single();
        Assert.Equal("FontSize=\"big\" is not a size this tool can read", site.Width.Reason);
    }

    // ───────────────────────── 格式佔位（F38） ─────────────────────────

    [Fact]
    public void Placeholder_detection_is_linear_on_brace_heavy_text()
    {
        // ⚠ 資安稽核 F38：每個 { 都往後找 }，沒有 } 的時候每次都掃到字串尾：大括號個數的平方
        var text = string.Concat(Enumerable.Repeat("a{", 500_000));
        var watch = Stopwatch.StartNew();
        Assert.False(TextRules.HasPlaceholder(text));
        Assert.True(TextRules.HasPlaceholder(text + "%s"));   // 後面的 %s 還是要看得到
        Assert.True(TextRules.HasPlaceholder(text + " {0}"));   // 緊接在 { 後面的 {0} 是 {{ 跳脫，所以隔一個空格
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }
}
