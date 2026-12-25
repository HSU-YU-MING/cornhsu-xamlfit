using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;

namespace XamlFit.Tests;

/// <summary>
/// Avalonia 那一趟的工作量不能被別人的 repo 放大（資安掃描 F15、F36、F47、F51、F52）。
/// 每一個都是「舊寫法要跑很久的輸入」＋時間上限＋答案跟小輸入一樣 —— 只換做法，不換答案。
/// </summary>
public class AvaloniaGrowthTests
{
    private const string AvaNs = "xmlns=\"https://github.com/avaloniaui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private const string FluentApp = $"""
        <Application {AvaNs} x:Class="Demo.App">
          <Application.Styles><FluentTheme /></Application.Styles>
        </Application>
        """;

    private static AvaloniaProject Project(params (string Rel, string Xaml)[] files) =>
        AvaloniaProject.Collect(
            [.. files.Select(f => (XDocument.Parse(f.Xaml), f.Rel))],
            ChromeTable.AvaloniaFluent().ThemeResourceKeys);

    private static AvaloniaProject Project(IEnumerable<(string Rel, string Xaml)> files) => Project([.. files]);

    private static XDocument Rewritten(string body, AvaloniaProject project, string rel)
    {
        var doc = XDocument.Parse($"<Window {AvaNs}>{body}</Window>");
        AvaloniaRewrite.Rewrite(doc, project, rel);
        return doc;
    }

    private static string? ReasonOf(XElement el) => AvaloniaRewrite.UnmodelledReason(el.Name.NamespaceName);

    private static string Repeat(string s, int n) => new StringBuilder(s.Length * n).Insert(0, s, n).ToString();

    /// <summary>
    /// F15：選擇器 <c>.a.a.a…a.b</c> 的重複類別。舊寫法每個 <c>Classes="a"</c> 的元素都要跟每條規則比近一千次才失敗。
    /// 重複的類別不改變比對結果（集合包含與否一樣），答案照舊：只有同時有 a 與 b 的元素被擋。
    /// </summary>
    [Fact]
    public void Repeated_class_tokens_in_selectors_do_not_multiply_matching_work()
    {
        var selector = Repeat(".a", 998) + ".b";
        Assert.True(selector.Length <= AvaloniaProject.MaxSelectorLength);
        var style = $"<Style Selector=\"{selector}\"><Setter Property=\"FontSize\" Value=\"9\"/></Style>";
        var p = Project(("App.axaml", FluentApp), ("Styles.axaml", $"<Styles {AvaNs}>{Repeat(style, 1000)}</Styles>"));
        Assert.Null(p.ScopeReason("Main.axaml"));

        var watch = Stopwatch.StartNew();
        var doc = Rewritten($"<StackPanel>{Repeat("<Border Classes=\"a\"/>", 1000)}<Border Classes=\"b a\"/></StackPanel>", p, "Main.axaml");
        watch.Stop();
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"took {watch.Elapsed.TotalSeconds:F1} s");

        var borders = doc.Descendants().Where(e => e.Name.LocalName == "Border").ToList();
        Assert.All(borders.Take(1000), b => Assert.Null(ReasonOf(b)));
        Assert.Contains("sets FontSize", ReasonOf(borders[^1]));
    }

    /// <summary>
    /// F51：沒有型別的規則（<c>.c1,.c2,…</c>）全在同一個桶，舊寫法每個元素要跟全部比兩次。
    /// 沒有類別、沒有名字的元素不可能被任何一條帶類別的規則比到 —— 答案一樣是「沒被擋」。
    /// </summary>
    [Fact]
    public void Many_typeless_class_rules_do_not_cost_every_element_a_full_scan()
    {
        const int rules = 4900;
        var styles = Enumerable.Range(0, rules).Chunk(250).Select(chunk =>
            $"<Style Selector=\"{string.Join(",", chunk.Select(i => $".c{i}"))}\"><Setter Property=\"Padding\" Value=\"1\"/></Style>");
        var p = Project(("App.axaml", FluentApp), ("Styles.axaml", $"<Styles {AvaNs}>{string.Concat(styles)}</Styles>"));
        Assert.Null(p.ScopeReason("Main.axaml"));

        var watch = Stopwatch.StartNew();
        var doc = Rewritten($"<StackPanel>{Repeat("<Border/>", 150_000)}<Border Classes=\"c{rules - 1}\"/><Border Name=\"x\" Classes=\"c7\"/></StackPanel>", p, "Main.axaml");
        watch.Stop();
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"took {watch.Elapsed.TotalSeconds:F1} s");

        var borders = doc.Descendants().Where(e => e.Name.LocalName == "Border").ToList();
        Assert.All(borders.Take(150_000), b => Assert.Null(ReasonOf(b)));
        Assert.Contains($".c{rules - 1}", ReasonOf(borders[^2]));   // 那條規則所在的那份樣式
        Assert.Contains(".c7,", ReasonOf(borders[^1]));
    }

    /// <summary>
    /// F52：每個元素都要找自己屬於哪個 App。舊寫法每次把全部 App 資料夾掃一遍（元素數 × App 數）。
    /// 答案照舊：樣式只擋它那個 App 底下的檔。
    /// </summary>
    [Fact]
    public void Many_app_folders_do_not_cost_every_element_a_scan_of_all_apps()
    {
        const int apps = 6000;
        var files = Enumerable.Range(0, apps).Select(i => ($"apps/A{i}/App.axaml", FluentApp)).Append(
            ("apps/A17/Styles.axaml", $"<Styles {AvaNs}><Style Selector=\"Button\"><Setter Property=\"Padding\" Value=\"3\"/></Style></Styles>"));
        var p = Project(files);

        var watch = Stopwatch.StartNew();
        var body = $"<StackPanel>{Repeat("<Border/>", 40_000)}<Button/></StackPanel>";
        var inside = Rewritten(body, p, "apps/A17/Views/Main.axaml");
        var outside = Rewritten(body, p, "apps/A4321/Views/Main.axaml");
        watch.Stop();
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"took {watch.Elapsed.TotalSeconds:F1} s");

        Assert.Contains("Padding", ReasonOf(inside.Descendants().Single(e => e.Name.LocalName == "Button")));
        Assert.Null(ReasonOf(outside.Descendants().Single(e => e.Name.LocalName == "Button")));
        Assert.All(inside.Descendants().Where(e => e.Name.LocalName == "Border"), b => Assert.Null(ReasonOf(b)));
        Assert.Contains("App.axaml", p.ScopeReason("lib/Card.axaml"));
    }

    /// <summary>
    /// F36：每個 ResourceInclude 都拿 Source 去比掃描範圍裡的每一個路徑（引用數 × 檔案數）。
    /// 答案照舊：第一個對不上的引用就是那個 App 擋下來的原因；對得上的不擋。
    /// </summary>
    [Fact]
    public void Many_resource_includes_do_not_cost_a_scan_of_every_file_each()
    {
        const int files = 15_000;
        var views = Enumerable.Range(0, files).Select(i => ($"App/Views/V{i}.axaml", $"<UserControl {AvaNs}/>"));
        var includes = $"<ResourceDictionary {AvaNs}>{Repeat("<ResourceInclude Source=\"/Views/V14999.axaml\"/><MergeResourceInclude Source=\"avares://Demo/views/v5000.AXAML\"/>", 10_000)}</ResourceDictionary>";
        var missing = $"<ResourceDictionary {AvaNs}>{Repeat("<ResourceInclude Source=\"/Views/Nope.axaml\"/>", 10_000)}</ResourceDictionary>";

        var watch = Stopwatch.StartNew();
        var fine = Project(views.Append(("App/App.axaml", FluentApp)).Append(("App/Res.axaml", includes)));
        var blocked = Project(views.Append(("App/App.axaml", FluentApp)).Append(("App/Res.axaml", missing)));
        watch.Stop();
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"took {watch.Elapsed.TotalSeconds:F1} s");

        Assert.Null(fine.ScopeReason("App/Views/V1.axaml"));
        Assert.Equal("App/Res.axaml merges resources from '/Views/Nope.axaml', which is not among the scanned files", blocked.ScopeReason("App/Views/V1.axaml"));
    }

    /// <summary>
    /// F47：擋下整個範圍的原因句可以很長（StyleInclude 的 Source 原樣抄進去）。舊寫法每個元素都把它重新轉義一次、
    /// 內距表每次查都再解回來一次（元素數 × 原因長度）。答案照舊：每個元素帶同一句原因。
    /// </summary>
    [Fact]
    public void A_long_scope_reason_is_not_escaped_again_for_every_element()
    {
        var source = "avares://Other/" + Repeat("x", 1_000_000) + ".axaml";
        var p = Project(("App.axaml", $"<Application {AvaNs}><Application.Styles><FluentTheme/><StyleInclude Source=\"{source}\"/></Application.Styles></Application>"));
        var expected = AvaloniaRewrite.ReasonPrefix + p.ScopeReason("Main.axaml");
        Assert.Contains(source, expected);

        var table = ChromeTable.AvaloniaFluent().ForRewrittenAvalonia();
        var watch = Stopwatch.StartNew();
        var doc = Rewritten($"<StackPanel>{Repeat("<Button/>", 3000)}</StackPanel>", p, "Main.axaml");
        var buttons = doc.Descendants().Where(e => e.Name.LocalName == "Button").ToList();
        var reasons = buttons.Select(b => table.Lookup(b.Name).Why).ToList();
        watch.Stop();
        Assert.True(watch.Elapsed.TotalSeconds < 5, $"took {watch.Elapsed.TotalSeconds:F1} s");

        Assert.Equal(3000, reasons.Count);
        Assert.All(reasons, r => Assert.Equal(expected, r));
    }

    // ── 換了做法、答案不能變：跟舊寫法逐一對答案 ──

    /// <summary>
    /// 規則的索引（F51）只能剔除不可能比到的規則：隨機的選擇器（重複類別、名字、型別、/template/、逗號）、
    /// 隨機的元素（字面類別、綁定的類別、Classes.x、Name 與 x:Name），在幾個 App 與不在 App 底下的檔，
    /// 答案要跟逐條比的版本（<c>ReasonForByScan</c>）每一個都一樣。
    /// </summary>
    [Fact]
    public void Indexed_style_matching_gives_the_same_reason_as_scanning_every_rule()
    {
        string[] types = ["Button", "Border", "TextBlock", "StackPanel"];
        string[] classes = ["a", "b", "c", "d"];
        string[] names = ["n1", "n2"];
        string[] setters = ["Padding", "FontSize", "Background", "TextElement.FontWeight"];
        string[] folders = ["A/", "A/Sub/", "B/", "lib/"];
        var compared = 0;
        var blocked = 0;

        for (var seed = 0; seed < 200; seed++)
        {
            var rnd = new Random(seed);
            T Pick<T>(T[] from) => from[rnd.Next(from.Length)];

            string Alternative()
            {
                var s = "";
                if (rnd.Next(3) > 0) s += Pick(types);
                for (var k = rnd.Next(4); k > 0; k--) s += "." + Pick(classes);
                if (rnd.Next(4) == 0) s += "#" + Pick(names);
                if (rnd.Next(6) == 0) s += ":pointerover";
                if (rnd.Next(8) == 0) s = "StackPanel > " + s;
                if (rnd.Next(10) == 0) s += " /template/ ContentPresenter";
                return s.Length == 0 ? "*" : s;
            }

            string Styles()
            {
                var sb = new StringBuilder();
                for (var k = rnd.Next(1, 12); k > 0; k--)
                {
                    var selector = string.Join(", ", Enumerable.Range(0, rnd.Next(1, 4)).Select(_ => Alternative()));
                    sb.Append($"<Style Selector=\"{selector}\"><Setter Property=\"{Pick(setters)}\" Value=\"1\"/></Style>");
                }
                if (rnd.Next(5) == 0) sb.Append($"<ControlTheme x:Key=\"{{x:Type {Pick(types)}}}\" TargetType=\"{Pick(types)}\"/>");
                return sb.ToString();
            }

            var files = new List<(string, string)> { ("A/App.axaml", FluentApp), ("B/App.axaml", FluentApp) };
            foreach (var folder in folders)
                if (rnd.Next(3) > 0) files.Add(($"{folder}Styles{rnd.Next(100)}.axaml", $"<Styles {AvaNs}>{Styles()}</Styles>"));
            var p = Project([.. files]);

            string Element()
            {
                var attrs = "";
                switch (rnd.Next(5))
                {
                    case 0: break;
                    case 1: attrs += $" Classes=\"{string.Join(" ", Enumerable.Range(0, rnd.Next(1, 4)).Select(_ => Pick(classes)))}\""; break;
                    case 2: attrs += " Classes=\"{Binding C}\""; break;
                    case 3: attrs += $" Classes.{Pick(classes)}=\"{{Binding On}}\""; break;
                    default: attrs += $" Classes=\"{Pick(classes)}, {Pick(classes)}\""; break;
                }
                if (rnd.Next(4) == 0) attrs += $" Name=\"{Pick(names)}\"";
                else if (rnd.Next(6) == 0) attrs += $" x:Name=\"{Pick(names)}\"";
                return $"<{Pick(types)}{attrs}/>";
            }

            var doc = XDocument.Parse($"<Window {AvaNs}><StackPanel>{string.Concat(Enumerable.Range(0, 40).Select(_ => Element()))}</StackPanel></Window>");
            foreach (var rel in new[] { "A/V.axaml", "a/sub/V.axaml", "B/x/V.axaml", "lib/V.axaml", "Other/V.axaml", "V.axaml" })
                foreach (var el in doc.Root!.Descendants())
                    foreach (var inherited in new[] { false, true })
                    {
                        var expected = p.ReasonForByScan(el, rel, inherited);
                        Assert.Equal(expected, p.ReasonFor(el, rel, inherited));
                        compared++;
                        if (expected is not null) blocked++;
                    }
        }
        Assert.True(blocked > compared / 10 && blocked < compared * 9 / 10, $"{blocked} of {compared} blocked: the random cases should exercise both answers");
    }

    /// <summary>App 的歸屬（F52）：不逐一比的找法，跟「以它開頭、取最長的」答案一樣（大小寫不分、反斜線、巢狀的 App）。</summary>
    [Fact]
    public void Finding_the_app_of_a_file_gives_the_same_answer_as_comparing_every_app()
    {
        (string Dir, string Theme)[] apps =
        [
            ("", "<FluentTheme/>"), ("samples/", "<SimpleTheme/>"), ("samples/Demo/", "<FluentTheme/>"),
            ("Samples/demo/Inner/", "<SimpleTheme/>"), ("src/App.Core/", "<FluentTheme/>"), ("src/App/", "<SimpleTheme/>"),
        ];
        var p = Project(apps.Select(a => ($"{a.Dir}App.axaml", $"<Application {AvaNs}><Application.Styles>{a.Theme}</Application.Styles></Application>")));

        string? Naive(string rel)
        {
            var r = rel.Replace('\\', '/');
            var dir = r.LastIndexOf('/') is var s and >= 0 ? r[..(s + 1)] : "";
            string? best = null;
            foreach (var (app, theme) in apps)
                if ((app.Length == 0 || dir.StartsWith(app, StringComparison.OrdinalIgnoreCase)) && (best is null || app.Length > best.Length))
                    best = app;
            return best is null ? null : apps.Single(a => a.Dir == best).Theme[1..^2];
        }

        string[] rels =
        [
            "Main.axaml", "samples/Main.axaml", "SAMPLES/x/Main.axaml", "samples/Demo/Main.axaml", "samples/demo/inner/deep/V.axaml",
            "samples\\Demo\\Inner\\V.axaml", "samples/DemoX/V.axaml", "src/App.Core/V.axaml", "src/App/V.axaml", "src/App.CoreX/V.axaml",
            "src/Ap/V.axaml", "/abs/V.axaml", "a//b/V.axaml",
        ];
        foreach (var rel in rels)
            Assert.Equal(Naive(rel), p.ThemeOf(rel));
    }

    /// <summary>引用的檔在不在掃描範圍（F36）：查表的答案跟逐一比路徑（等於，或以 "/" + 路徑結尾，大小寫不分）一樣。</summary>
    [Theory]
    [InlineData("/Views/Main.axaml", true)]
    [InlineData("Views/Main.axaml", true)]
    [InlineData("avares://Demo/views/MAIN.axaml", true)]
    [InlineData("avares://Demo/App/Views/Main.axaml", true)]
    [InlineData("App/Views/Main.axaml", true)]
    [InlineData("Main.axaml", true)]
    [InlineData("ain.axaml", false)]
    [InlineData("iews/Main.axaml", false)]
    [InlineData("pp/Views/Main.axaml", false)]
    [InlineData("Other/Views/Main.axaml", false)]
    [InlineData("avares://Demo", false)]
    [InlineData("/", false)]
    [InlineData("App/Views", false)]
    public void Finding_an_included_file_gives_the_same_answer_as_comparing_every_path(string source, bool inside)
    {
        var p = Project(("App/App.axaml", FluentApp), ("App/Views/Main.axaml", $"<UserControl {AvaNs}/>"),
            ("App/Res.axaml", $"<ResourceDictionary {AvaNs}><ResourceInclude Source=\"{source}\"/></ResourceDictionary>"));
        Assert.Equal(inside, p.ScopeReason("App/Views/Main.axaml") is null);
    }
}
