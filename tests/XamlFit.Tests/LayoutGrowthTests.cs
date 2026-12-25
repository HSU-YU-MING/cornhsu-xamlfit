using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;
using Xunit.Abstractions;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// 資安稽核 2026-12-25：寬度解析在精心設計的 XAML 上成長得比輸入快（每個位置把同一排、同一個 Grid、
/// 同一串放置關係從頭再算一次），幾 KB 到 1 MB 的檔案就能讓 CI 跑到逾時；還有一條會遞迴到堆疊溢位。
///
/// 每個測試：一個放大的輸入 + 牆鐘上限（舊的寫法實測遠遠超過，數字寫在各測試的註解裡），
/// 再確認答案跟沒有快取時（每個位置用全新的解析器）一模一樣 —— 快取是備忘，不准改變任何結果。
/// </summary>
public class LayoutGrowthTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    /// <summary>一份文件、一份樣式索引；每次 <see cref="NewResolver"/> 都是全新的量測器與解析器（= 沒有任何快取）。</summary>
    private sealed class Lab
    {
        public XDocument Doc { get; }
        public StyleIndex Styles { get; } = new() { SystemScrollBarWidth = Chrome.ScrollBarWidth };
        public RowSharing Sharing { get; init; } = RowSharing.WholeRow;
        public Func<XElement, IReadOnlyList<(XElement Element, string File)>?>? Placements { get; init; }
        public Func<string, string?>? Strings { get; init; }

        public Lab(string xaml, params (string File, string Xaml)[] dictionaries)
        {
            Doc = XDocument.Parse(xaml, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
            Doc.AddAnnotation(new SourceFile("Page.xaml"));
            Styles.Add(Doc, "Page.xaml");
            foreach (var (file, content) in dictionaries)
            {
                var dictionary = XDocument.Parse(content, LoadOptions.SetLineInfo);
                dictionary.AddAnnotation(new SourceFile(file));
                Styles.Add(dictionary, file);
            }
        }

        public WidthResolver NewResolver() => NewResolver(out _);

        public WidthResolver NewResolver(out ElementMeasurer measurer)
        {
            measurer = new ElementMeasurer(Fonts(), Styles, Chrome, MonoFamily, MonoSize) { ResourceText = Strings };
            return new WidthResolver(Chrome, Styles, measurer) { Sharing = Sharing, PlacementsOf = Placements };
        }

        public List<XElement> All(string local) => [.. Doc.Descendants().Where(e => e.Name.LocalName == local)];
    }

    /// <summary>用同一個解析器解全部位置，量時間；回傳結果。</summary>
    private List<AvailableWidth> Timed(string what, WidthResolver resolver, IReadOnlyList<XElement> sites)
    {
        var watch = Stopwatch.StartNew();
        var results = sites.Select(s => resolver.Resolve(s)).ToList();
        watch.Stop();
        output.WriteLine($"{what}: {sites.Count} sites in {watch.Elapsed.TotalMilliseconds:F0} ms");
        Assert.True(watch.Elapsed < Bound, $"{what} took {watch.Elapsed}");
        return results;
    }

    /// <summary>抽幾個位置，跟「每個位置一個全新的解析器」（沒有快取）的答案逐欄比對（record 相等含每一個欄位）。</summary>
    private static void SameAsUncached(Lab lab, IReadOnlyList<XElement> sites, IReadOnlyList<AvailableWidth> results)
    {
        foreach (var i in new[] { 0, 1, sites.Count / 2, sites.Count - 2, sites.Count - 1 }.Where(i => i >= 0 && i < sites.Count).Distinct())
            Assert.Equal(lab.NewResolver().Resolve(sites[i]), results[i]);
    }

    // ───────────── F12：同一排的兄弟 ─────────────

    [Theory]
    [InlineData(RowSharing.WholeRow)]
    [InlineData(RowSharing.Preceding)]
    public void A_long_horizontal_row_measures_each_sibling_once(RowSharing sharing)
    {
        // 舊的寫法：每個位置把整排兄弟重量一次（N² 次 DesiredWidth，每次又解一串樣式）。
        // 實測 N=400：WholeRow 約 27 秒、Preceding 約 13 秒（N=600 時 60／27 秒）；現在約 0.3–0.7 秒。剩下的 N² 主要在 StyleIndex.ResolveEx
        // （每次查面板的屬性都把它的子元素掃一遍找屬性元素），不在這裡。
        const int n = 400;
        var lab = new Lab($"<StackPanel {Ns} Orientation=\"Horizontal\" Width=\"100000\">"
                          + string.Concat(Enumerable.Repeat("<TextBlock Text=\"ab\"/>", n)) + "</StackPanel>")
        { Sharing = sharing };
        var sites = lab.All("TextBlock");

        var results = Timed($"row ({sharing})", lab.NewResolver(), sites);

        // 字級 10 的等寬字："ab" = 10 px
        for (var i = 0; i < n; i++)
        {
            Assert.Equal(WidthStatus.Known, results[i].Status);
            Assert.Equal(sharing == RowSharing.WholeRow ? 100000 - 10 * (n - 1) : 100000 - 10 * i, results[i].Px, 3);
        }
        SameAsUncached(lab, sites, results);
    }

    [Fact]
    public void A_long_dock_panel_measures_each_sibling_once()
    {
        // DockShare 跟 Share 同一個根因（同一個備忘）。舊的寫法 N=400 約 28 秒。
        const int n = 400;
        var lab = new Lab($"<DockPanel {Ns} Width=\"100000\" LastChildFill=\"False\">"
                          + string.Concat(Enumerable.Repeat("<TextBlock Text=\"ab\"/>", n)) + "</DockPanel>");
        var sites = lab.All("TextBlock");
        var results = Timed("dock", lab.NewResolver(), sites);
        Assert.All(results, r => Assert.Equal(100000 - 10 * (n - 1), r.Px, 3));
        SameAsUncached(lab, sites, results);
    }

    [Fact]
    public void Neighbour_text_is_still_counted_on_a_cache_hit()
    {
        // 兄弟的文字是在地化字串：寬度取決於譯文（DependsOnNeighbourText），報告的 NeighbourTextUses 也從這些計數來。
        // 快取命中時要把「重算會查幾次」補回去 —— 總數跟每個位置各自重算的加總一樣。
        var strings = new Dictionary<string, string> { ["k"] = "abc" };
        var lab = new Lab($"<StackPanel {Ns} Orientation=\"Horizontal\" Width=\"1000\">"
                          + "<TextBlock Text=\"{DynamicResource k}\"/><TextBlock Text=\"{DynamicResource nope}\"/><TextBlock Text=\"ab\"/><TextBlock Text=\"cd\"/>"
                          + "</StackPanel>")
        { Strings = strings.GetValueOrDefault };
        var sites = lab.All("TextBlock");

        var cached = lab.NewResolver(out var shared);
        var results = sites.Select(s => cached.Resolve(s)).ToList();

        int lookups = 0, misses = 0;
        for (var i = 0; i < sites.Count; i++)
        {
            var fresh = lab.NewResolver(out var own).Resolve(sites[i]);
            Assert.Equal(fresh, results[i]);
            lookups += own.ResourceLookups;
            misses += own.ResourceMisses;
        }
        Assert.True(results[2].DependsOnNeighbourText);
        Assert.Equal(lookups, shared.ResourceLookups);
        Assert.Equal(misses, shared.ResourceMisses);
    }

    // ───────────── F43 與 F31：Visibility 綁定的轉換器 ─────────────

    [Fact]
    public void Bound_visibility_in_a_row_does_not_rescan_the_resources_for_every_pair()
    {
        // 每個位置對每個兄弟問兩次 VisibleWhen，每次都把往上的所有資源掃一遍。
        // 舊的寫法 N=200、R=6000：約 46 秒；現在每個元素問一次、每個資源區塊建一次索引。
        const int n = 200, r = 6000;
        var lab = new Lab($"<StackPanel {Ns} Orientation=\"Horizontal\" Width=\"100000\"><StackPanel.Resources>"
                          + string.Concat(Enumerable.Range(0, r).Select(i => $"<Thickness x:Key=\"t{i}\">1</Thickness>"))
                          + "<BooleanToVisibilityConverter x:Key=\"b2v\"/></StackPanel.Resources>"
                          + string.Concat(Enumerable.Repeat("<TextBlock Text=\"ab\" Visibility=\"{Binding A, Converter={StaticResource missing}}\"/>", n))
                          + "<TextBlock Text=\"abcd\" Visibility=\"{Binding B, Converter={StaticResource b2v}}\"/>"
                          + "<TextBlock Text=\"abcdef\" Visibility=\"{Binding B, Converter={StaticResource b2v}}\"/>"
                          + "</StackPanel>");
        var sites = lab.All("TextBlock");
        var results = Timed("bound visibility", lab.NewResolver(), sites);
        SameAsUncached(lab, sites, results);
    }

    [Fact]
    public void A_huge_converter_attribute_is_matched_in_linear_time()
    {
        // 「{StaticResource」後面接一大串空白、沒有右括號：舊的樣式每次比對 n² 次回溯，同一排的每個位置又各比兩次。
        // 舊的寫法 100,000 個空白、20 個位置：約 21 秒（每次比對約 0.5 秒）。
        const int n = 20;
        var huge = "{Binding X, Converter={StaticResource" + new string(' ', 100_000) + "x}";
        var lab = new Lab($"<StackPanel {Ns} Orientation=\"Horizontal\" Width=\"100000\">"
                          + $"<Button Width=\"30\" Visibility=\"{huge}\"/>"
                          + string.Concat(Enumerable.Repeat("<TextBlock Text=\"ab\"/>", n)) + "</StackPanel>");
        var sites = lab.All("TextBlock");
        var results = Timed("huge converter", lab.NewResolver(), sites);
        Assert.All(results, x => Assert.Equal(100000 - 30 - 10 * (n - 1), x.Px, 3));
    }

    [Fact]
    public void The_converter_pattern_accepts_exactly_the_strings_it_used_to()
    {
        // 新舊兩個樣式在所有短字串上逐一比對：成不成功、Trim 過的鍵都要一樣
        var old = new Regex(@"^\{(?:Static|Dynamic)Resource\s+([^}]+)\}$");
        var alphabet = new[] { ' ', '\t', '\n', '\u00A0', 'x', '{', '}', ',' };
        var prefixes = new[] { "{StaticResource", "{DynamicResource", "{StaticResourc", "{Static Resource", "StaticResource", "" };
        var tails = new List<string> { "" };
        for (var length = 1; length <= 6; length++)
            tails.AddRange(tails.Where(t => t.Length == length - 1).SelectMany(t => alphabet.Select(c => t + c)).ToList());

        var checkedCount = 0;
        foreach (var prefix in prefixes)
            foreach (var tail in tails)
            {
                var value = prefix + tail;
                var m = old.Match(value);
                Assert.Equal(m.Success ? m.Groups[1].Value.Trim() : null, WidthResolver.ConverterKey(value));
                checkedCount++;
            }
        Assert.True(checkedCount > 1_000_000);

        var watch = Stopwatch.StartNew();
        Assert.Null(WidthResolver.ConverterKey("{StaticResource" + new string(' ', 1_000_000) + "x"));
        Assert.Equal("x", WidthResolver.ConverterKey("{StaticResource" + new string(' ', 1_000_000) + "x}"));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
    }

    // ───────────── F8：Width="0" 的面板與動畫 ─────────────

    [Fact]
    public void Collapsed_panels_look_up_their_storyboards_once_per_document()
    {
        // 每個位置的每一層 Width="0" 祖先都把整份文件掃一遍找動畫（位置 × 層數 × 文件大小）。
        // 舊的寫法 40 層 × 300 個位置、文件另有 60,000 個元素：約 21 秒。
        const int depth = 40, n = 300, filler = 60_000;
        var lab = new Lab($"<Grid {Ns}><Grid.Resources><Storyboard x:Key=\"Open\">"
                          + "<DoubleAnimation Storyboard.TargetName=\"p\" Storyboard.TargetProperty=\"Width\" To=\"0\"/>"
                          + "<DoubleAnimation Storyboard.TargetName=\"p\" Storyboard.TargetProperty=\"Width\" To=\"280\"/>"
                          + "</Storyboard></Grid.Resources>"
                          + string.Concat(Enumerable.Repeat("<Border x:Name=\"p\" Width=\"0\">", depth))
                          + "<StackPanel>" + string.Concat(Enumerable.Repeat("<TextBlock Text=\"a\"/>", n)) + "</StackPanel>"
                          + string.Concat(Enumerable.Repeat("</Border>", depth))
                          + "<Canvas>" + string.Concat(Enumerable.Repeat("<Rectangle/>", filler)) + "</Canvas></Grid>");
        var sites = lab.All("TextBlock");
        var results = Timed("collapsed panels", lab.NewResolver(), sites);
        Assert.All(results, x => Assert.Equal(280, x.Px, 3));
        SameAsUncached(lab, sites, results);
    }

    // ───────────── F18：一層層的放置關係 ─────────────

    [Fact]
    public void A_chain_of_user_controls_is_walked_once_per_placement()
    {
        // 七個檔案，每個檔案放 k 個前一個 UserControl：從最裡面走出去是 k^6 次走訪。
        // 舊的寫法 k=9（53 萬次走訪）：約 9 秒（k=12 就是 300 萬次）；現在每個放置點每個深度只走一次。
        var (sites, placements) = Chain(9, out var styles);
        var results = Timed("placement chain", new WidthResolver(Chrome, styles, new ElementMeasurer(Fonts(), styles, Chrome, MonoFamily, MonoSize)) { PlacementsOf = placements }, sites);

        // 跟只有一個放置點的同一串（k=1）答案一樣：最外層視窗的寬（Width=800 − 視窗邊框）
        var (small, smallPlacements) = Chain(1, out var smallStyles);
        var expected = new WidthResolver(Chrome, smallStyles, new ElementMeasurer(Fonts(), smallStyles, Chrome, MonoFamily, MonoSize)) { PlacementsOf = smallPlacements }.Resolve(small[0]);
        Assert.Equal(WidthStatus.Known, expected.Status);
        Assert.All(results, x => Assert.Equal((expected.Status, expected.Px, expected.Reason), (x.Status, x.Px, x.Reason)));
    }

    /// <summary>
    /// 檔案 0 是 x:Class="N.C0" 的 StackPanel，裡面兩個 TextBlock；檔案 i 放 k 個 &lt;l:C(i-1)/&gt;；最後一個是 Width=800 的視窗。
    /// </summary>
    private static (List<XElement> Sites, Func<XElement, IReadOnlyList<(XElement, string)>?> Placements) Chain(int k, out StyleIndex styles)
    {
        const string L = "xmlns:l=\"clr-namespace:N\"";
        var docs = new List<XDocument>
        {
            XDocument.Parse($"<StackPanel {Ns} {L} x:Class=\"N.C0\"><TextBlock Text=\"a\"/><TextBlock Text=\"b\"/></StackPanel>", LoadOptions.SetLineInfo),
        };
        for (var i = 1; i <= 6; i++)
        {
            var inner = string.Concat(Enumerable.Repeat($"<l:C{i - 1}/>", k));
            docs.Add(XDocument.Parse(i < 6
                ? $"<StackPanel {Ns} {L} x:Class=\"N.C{i}\">{inner}</StackPanel>"
                : $"<Window {Ns} {L} x:Class=\"N.C{i}\" Width=\"800\" ResizeMode=\"NoResize\"><StackPanel>{inner}</StackPanel></Window>", LoadOptions.SetLineInfo));
        }
        styles = new StyleIndex { SystemScrollBarWidth = Chrome.ScrollBarWidth };
        for (var i = 0; i < docs.Count; i++)
        {
            docs[i].AddAnnotation(new SourceFile($"C{i}.xaml"));
            styles.Add(docs[i], $"C{i}.xaml");
        }

        IReadOnlyList<(XElement, string)>? Placements(XElement root)
        {
            var cls = (string?)root.Attribute(X + "Class");
            var index = docs.FindIndex(d => d.Root == root);
            if (cls is null || index < 0 || index + 1 >= docs.Count) return null;
            return [.. docs[index + 1].Descendants().Where(e => e.Name.LocalName == cls[2..]).Select(e => (e, $"C{index + 1}.xaml"))];
        }

        return ([.. docs[0].Descendants().Where(e => e.Name.LocalName == "TextBlock")], Placements);
    }

    // ───────────── F32：放在自己的 DataGrid 星號欄標題裡的 UserControl ─────────────

    [Fact]
    public void A_user_control_in_its_own_star_column_header_stops_at_the_depth_limit()
    {
        // 以前 StarColumnWidth 固定用深度 1 去解 DataGrid，深度在 1 與 2 之間來回，一路遞迴到 StackOverflow（整個程序死掉）。
        // ⚠ 這個測試不能真的去撞堆疊溢位（接不住，測試主機會跟著死）：PlacementsOf 每繞一圈被叫一次，
        //   超過 50 次就丟例外 —— 修正退化時測試失敗，而不是把測試主機一起拖垮（50 圈的堆疊離溢位很遠）。
        var doc = XDocument.Parse(
            $"<UserControl {Ns} xmlns:l=\"clr-namespace:N\" x:Class=\"N.A\"><StackPanel><TextBlock x:Name=\"probe\" Text=\"Hi\"/>"
            + "<DataGrid HeadersVisibility=\"Column\"><DataGrid.Columns><DataGridTemplateColumn Width=\"*\"><DataGridTemplateColumn.Header>"
            + "<l:A/></DataGridTemplateColumn.Header></DataGridTemplateColumn></DataGrid.Columns></DataGrid></StackPanel></UserControl>",
            LoadOptions.SetLineInfo);
        doc.AddAnnotation(new SourceFile("A.xaml"));
        var styles = new StyleIndex { SystemScrollBarWidth = Chrome.ScrollBarWidth };
        styles.Add(doc, "A.xaml");
        var self = doc.Descendants().Single(e => e.Name.LocalName == "A");

        var calls = 0;
        var resolver = new WidthResolver(Chrome, styles, new ElementMeasurer(Fonts(), styles, Chrome, MonoFamily, MonoSize))
        {
            PlacementsOf = root =>
            {
                if (++calls > 50) throw new InvalidOperationException("the placement cycle is not cut off by the depth limit");
                return root == doc.Root ? [(self, "A.xaml")] : null;
            },
        };

        var width = resolver.Resolve(Probe(doc));
        output.WriteLine($"{width.Status}: {width.Reason} ({calls} placement lookups)");
        // 保守的答案：量不到（巢狀太深），不是一個看起來放得下的數字
        Assert.Equal(WidthStatus.Unmeasurable, width.Status);
        Assert.Contains("too deep", width.Reason, StringComparison.Ordinal);
    }

    // ───────────── F24：同一個 Grid ─────────────

    [Fact]
    public void A_wide_auto_grid_is_solved_once_not_once_per_site()
    {
        // 每個位置都 new 一個求解器把整個 Grid 重解一次（每個 Auto 欄重讀全部欄定義、掃全部子元素）。
        // 舊的寫法 K=500 欄 × 500 個位置：約 30 秒。
        const int k = 500;
        var lab = new Lab($"<Window {Ns} Width=\"100000\" ResizeMode=\"NoResize\"><Grid ColumnDefinitions=\"{string.Join(",", Enumerable.Repeat("Auto", k))}\">"
                          + string.Concat(Enumerable.Range(0, k).Select(i => $"<TextBlock Grid.Column=\"{i}\" Text=\"ab\"/>")) + "</Grid></Window>");
        var sites = lab.All("TextBlock");
        var results = Timed("auto grid", lab.NewResolver(), sites);
        Assert.All(results, x => Assert.Equal(WidthStatus.Known, x.Status));
        SameAsUncached(lab, sites, results);
    }

    [Fact]
    public void A_star_grid_with_many_sites_is_distributed_once()
    {
        // 星號欄加 Auto 欄：不含探針的整組欄寬每個 Grid 只分一次（舊的寫法 K=6000、1,500 個位置：約 44 秒）
        const int k = 6000, n = 1500;
        var lab = new Lab($"<Window {Ns} Width=\"100000\" ResizeMode=\"NoResize\"><Grid ColumnDefinitions=\"Auto,{string.Join(",", Enumerable.Repeat("*", k))}\">"
                          + "<TextBlock Text=\"abcdef\"/>"
                          + string.Concat(Enumerable.Range(1, n).Select(i => $"<TextBlock Grid.Column=\"{i}\" Text=\"ab\"/>")) + "</Grid></Window>");
        var sites = lab.All("TextBlock").Skip(1).ToList();
        var results = Timed("star grid", lab.NewResolver(), sites);
        Assert.All(results, x => Assert.Equal(WidthStatus.Known, x.Status));
        SameAsUncached(lab, sites, results);
    }

    // ───────────── F26：星號分配 ─────────────

    [Fact]
    public void Distributing_many_star_columns_is_linear()
    {
        // 舊的寫法每定案一欄就從清單前面刪一個：n=200,000 約 19 秒
        const int n = 200_000;
        var specs = Enumerable.Repeat(new ColumnSpec(ColumnKind.Star, 1, 0, double.PositiveInfinity), n).ToList();
        var widths = new double[n];
        var watch = Stopwatch.StartNew();
        GridSolver.DistributeStars(specs, widths, n * 2.0);
        output.WriteLine($"{n} star columns in {watch.Elapsed.TotalMilliseconds:F0} ms");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"took {watch.Elapsed}");
        Assert.All(widths, w => Assert.Equal(2.0, w));
    }

    [Fact]
    public void The_star_distribution_is_bit_for_bit_what_it_was()
    {
        // 改寫只動了資料結構：每一欄的寬度跟舊的寫法（照抄在下面）逐位元相同，含 MinWidth／MaxWidth 重分的情形
        var random = new Random(20261225);
        for (var round = 0; round < 3000; round++)
        {
            var count = random.Next(1, 14);
            var specs = new List<ColumnSpec>();
            for (var i = 0; i < count; i++)
            {
                var kind = random.Next(4) switch { 0 => ColumnKind.Fixed, 1 => ColumnKind.Auto, _ => ColumnKind.Star };
                var value = kind == ColumnKind.Star ? random.Next(0, 4) * (random.Next(2) == 0 ? 1 : 0.37) : random.NextDouble() * 200;
                var min = random.Next(3) == 0 ? random.NextDouble() * 150 : 0;
                var max = random.Next(3) == 0 ? random.NextDouble() * 300 : double.PositiveInfinity;
                specs.Add(new ColumnSpec(kind, value, min, max));
            }
            var seed = specs.Select(s => s.Kind == ColumnKind.Star ? 0 : random.NextDouble() * 120).ToArray();
            var available = random.NextDouble() * 900;

            var expected = (double[])seed.Clone();
            OldDistributeStars(specs, expected, available);
            var actual = (double[])seed.Clone();
            GridSolver.DistributeStars(specs, actual, available);
            Assert.Equal(expected.Select(BitConverter.DoubleToInt64Bits), actual.Select(BitConverter.DoubleToInt64Bits));
        }
    }

    /// <summary>改寫前的 GridSolver.DistributeStars（8d83ad2），一字不改，當比對的基準。</summary>
    private static void OldDistributeStars(List<ColumnSpec> specs, double[] widths, double available)
    {
        var open = new List<int>();
        double used = 0;
        for (var i = 0; i < specs.Count; i++)
        {
            if (specs[i].Kind == ColumnKind.Star) open.Add(i);
            else used += widths[i];
        }

        var remaining = Math.Max(0, available - used);

        for (var guard = 0; open.Count > 0 && guard <= specs.Count; guard++)
        {
            double weight = 0;
            foreach (var i in open) weight += specs[i].Value;
            if (weight <= 0) { foreach (var i in open) widths[i] = GridSolver.Clamp(specs[i], 0); break; }

            double violation = 0;
            var shares = new Dictionary<int, (double Raw, double Clamped)>();
            foreach (var i in open)
            {
                var raw = remaining * specs[i].Value / weight;
                var clamped = GridSolver.Clamp(specs[i], raw);
                shares[i] = (raw, clamped);
                violation += clamped - raw;
            }

            List<int> freeze;
            if (Math.Abs(violation) < 1e-9) freeze = [.. open];
            else if (violation > 0) freeze = [.. open.Where(i => shares[i].Clamped > shares[i].Raw)];
            else freeze = [.. open.Where(i => shares[i].Clamped < shares[i].Raw)];

            foreach (var i in freeze)
            {
                widths[i] = shares[i].Clamped;
                remaining = Math.Max(0, remaining - shares[i].Clamped);
                open.Remove(i);
            }
        }
    }

    // ───────────── F27：DataGrid 的星號欄標題 ─────────────

    [Fact]
    public void Star_column_headers_split_their_data_grid_once()
    {
        // 每個星號欄的標題都把整個 DataGrid 的欄重讀、重分一次。舊的寫法 4,000 欄：約 44 秒。
        const int n = 4000;
        var lab = new Lab($"<Window {Ns}><DataGrid Width=\"100000\" HeadersVisibility=\"Column\" ScrollViewer.VerticalScrollBarVisibility=\"Disabled\"><DataGrid.Columns>"
                          + "<DataGridTextColumn Width=\"*\" Header=\"c\" Visibility=\"Collapsed\"/>"
                          + string.Concat(Enumerable.Repeat("<DataGridTextColumn Width=\"*\" Header=\"h\"/>", n))
                          + "</DataGrid.Columns></DataGrid></Window>");
        var sites = lab.All("DataGridTextColumn");
        var results = Timed("star headers", lab.NewResolver(), sites);
        // 一欄 = (100000 − 邊框 2) ÷ 1500 − 標題內距 10；Collapsed 的那一欄自己問的時候也算進去（多一欄）
        Assert.Equal((100000 - 2) / (double)(n + 1) - 10, results[0].Px, 3);
        Assert.All(results.Skip(1), x => Assert.Equal((100000 - 2) / (double)n - 10, x.Px, 3));
        SameAsUncached(lab, sites, results);
    }

    // ───────────── F30：依型別的 DataTemplate ─────────────

    [Fact]
    public void Typed_templates_share_one_scan_of_their_scope()
    {
        // 每個依型別的範本都把整個資源範圍掃一遍、每個元素再往上走到範圍頂端。
        // 舊的寫法 500 個範本、範圍裡 20,000 個元素：約 14 秒。
        const int templates = 500, depth = 20, leaves = 20_000;
        var lab = new Lab($"<Window {Ns}><Window.Resources>"
                          + string.Concat(Enumerable.Range(0, templates).Select(i => $"<DataTemplate DataType=\"T{i}\"><TextBlock Text=\"x\"/></DataTemplate>"))
                          + "</Window.Resources>"
                          + string.Concat(Enumerable.Repeat("<StackPanel>", depth))
                          + "<ContentControl Content=\"{Binding Page}\"/><Canvas>" + string.Concat(Enumerable.Repeat("<Grid/>", leaves)) + "</Canvas>"
                          + string.Concat(Enumerable.Repeat("</StackPanel>", depth)) + "</Window>");
        var sites = lab.All("TextBlock");
        var results = Timed("typed templates", lab.NewResolver(), sites);
        // 只有一個宿主：範本從它接著往上走，一路到根都沒有上界
        Assert.All(results, x => Assert.Equal(WidthStatus.NoDeclaredLimit, x.Status));
        SameAsUncached(lab, sites, results);
    }

    // ───────────── F28：一層層的範本、每層好幾份定義 ─────────────

    [Fact]
    public void Nested_templates_with_many_definitions_hit_the_template_budget()
    {
        // 每種按鈕的隱含樣式有 a 份定義，範本裡又放下一種按鈕：a + a² + a³ 次範本計算。
        // 舊的寫法 a=50（十二萬多次）：約 7 秒（答案是 Known）。超過預算的答案是保守的「量不到」，原因寫明是上限。
        var width = NestedTemplates(50, out var elapsed);
        output.WriteLine($"{width.Status}: {width.Reason} ({elapsed.TotalMilliseconds:F0} ms)");
        Assert.True(elapsed < Bound, $"took {elapsed}");
        Assert.Equal(WidthStatus.Unmeasurable, width.Status);
        Assert.Contains("safety limit", width.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Nested_templates_under_the_budget_are_unchanged()
    {
        // 語料裡一次判斷最多 6 個範本、一個樣式最多 9 份定義（avalondock 的 9 套主題）。
        // 9 份定義、三層全部巢狀 = 9 + 81 + 729 = 819 個，在預算內：照常算出內距 —— 跟只有一份定義時一樣
        var width = NestedTemplates(9, out _);
        Assert.Equal(WidthStatus.Known, width.Status);
        Assert.Equal(NestedTemplates(1, out _), width);
    }

    private static AvailableWidth NestedTemplates(int definitions, out TimeSpan elapsed)
    {
        string Style(string type, string inner) =>
            $"<Style TargetType=\"{type}\"><Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"{type}\">"
            + $"{inner}</ControlTemplate></Setter.Value></Setter></Style>";

        var dictionaries = new List<(string, string)>();
        for (var i = 0; i < definitions; i++)
        {
            // 每份定義寫得稍微不一樣（不同的 Tag），免得被當成同一份
            dictionaries.Add(($"Button{i}.xaml", $"<ResourceDictionary {Ns}>{Style("Button", $"<ToggleButton Tag=\"{i}\"><ContentPresenter/></ToggleButton>")}</ResourceDictionary>"));
            dictionaries.Add(($"Toggle{i}.xaml", $"<ResourceDictionary {Ns}>{Style("ToggleButton", $"<RepeatButton Tag=\"{i}\"><ContentPresenter/></RepeatButton>")}</ResourceDictionary>"));
            dictionaries.Add(($"Repeat{i}.xaml", $"<ResourceDictionary {Ns}>{Style("RepeatButton", $"<Border Tag=\"{i}\"><ContentPresenter/></Border>")}</ResourceDictionary>"));
        }
        var lab = new Lab($"<Window {Ns} Width=\"500\" ResizeMode=\"NoResize\"><StackPanel><Button x:Name=\"probe\" Content=\"x\"/></StackPanel></Window>", [.. dictionaries]);

        var watch = Stopwatch.StartNew();
        var width = lab.NewResolver().Resolve(Probe(lab.Doc));
        elapsed = watch.Elapsed;
        return width;
    }
}
