using System.Diagnostics;
using System.Xml.Linq;
using XamlFit.Core.Xaml;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// 樣式解析在惡意（或只是很大）的輸入上不能爆炸。每個測試都是「舊版要跑很久的大小」加一個時間上限，
/// 同時確認答案跟小輸入一樣（或是說明了原因的「不知道」）。
/// </summary>
public class StyleGrowthTests
{
    private static (StyleIndex Index, XElement Probe) Build(string page, params (string File, string Xaml)[] dictionaries)
    {
        var doc = XDocument.Parse(page);
        doc.AddAnnotation(new SourceFile("Views/Page.xaml"));
        var index = new StyleIndex();
        index.Add(doc, "Views/Page.xaml");
        foreach (var (file, xaml) in dictionaries) index.Add(XDocument.Parse(xaml), file);
        return (index, Probe(doc));
    }

    /// <summary>
    /// 每個鍵 L0…L{levels} 各定義 <paramref name="copies"/> 份，Ln 以 L(n+1) 為基底；最後一層設 FontSize=17。
    /// 舊版每一層的每一份都各走一次自己的基底：copies 的 levels+1 次方。
    /// </summary>
    private static string KeyedChain(int copies, int levels, string target = "TextBlock", string? lastSetter = "<Setter Property=\"FontSize\" Value=\"17\"/>")
    {
        var sb = new System.Text.StringBuilder($"<ResourceDictionary {Ns}>");
        for (var n = 0; n < levels; n++)
            for (var c = 0; c < copies; c++)
                sb.Append($"<Style x:Key=\"L{n}\" TargetType=\"{target}\" BasedOn=\"{{StaticResource L{n + 1}}}\"/>");
        for (var c = 0; c < copies; c++)
            sb.Append($"<Style x:Key=\"L{levels}\" TargetType=\"{target}\">{lastSetter}</Style>");
        return sb.Append("</ResourceDictionary>").ToString();
    }

    [Fact]
    public void Duplicated_keyed_styles_in_a_based_on_chain_do_not_blow_up()
    {
        // ⚠ 資安稽核 F9：同一個鍵定義好幾份、一層接一層 BasedOn。舊版每條路徑各帶一份「走過的樣式」，
        //   沒有記住算過的答案：3 份 × 17 層 ＝ 3 的 17 次方次查找（舊版實測見 PR 說明），CI 直接卡到逾時
        var (index, probe) = Build($"<Window {Ns}><TextBlock x:Name=\"probe\" Style=\"{{StaticResource L0}}\"/></Window>",
            ("Themes/Pr.xaml", KeyedChain(copies: 3, levels: 16)));

        var watch = Stopwatch.StartNew();
        var r = index.ResolveEx(probe, "FontSize", inheritable: true);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal("17", r.Value);   // 跟每個鍵只有一份時一樣
    }

    [Fact]
    public void Duplicated_implicit_styles_based_on_other_types_do_not_blow_up()
    {
        // F9 的另一種寫法：不寫 Style 屬性，隱含 TextBlock 樣式以 A1 型別為基底，A1…A15 每個型別各有好幾份隱含樣式
        var sb = new System.Text.StringBuilder($"<ResourceDictionary {Ns}>");
        sb.Append("<Style TargetType=\"TextBlock\" BasedOn=\"{StaticResource {x:Type A1}}\"/>");
        for (var n = 1; n < 16; n++)
            for (var c = 0; c < 3; c++)
                sb.Append($"<Style TargetType=\"A{n}\" BasedOn=\"{{StaticResource {{x:Type A{n + 1}}}}}\"/>");
        for (var c = 0; c < 3; c++)
            sb.Append("<Style TargetType=\"A16\"><Setter Property=\"FontSize\" Value=\"17\"/></Style>");
        sb.Append("</ResourceDictionary>");

        var (index, probe) = Build($"<Window {Ns}><TextBlock x:Name=\"probe\"/></Window>", ("Themes/Pr.xaml", sb.ToString()));

        var watch = Stopwatch.StartNew();
        var r = index.ResolveEx(probe, "FontSize", inheritable: true);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal("17", r.Value);
    }

    [Fact]
    public void Template_lookup_through_duplicated_styles_does_not_blow_up()
    {
        // ⚠ 資安稽核 F23：範本查找是另一條遞迴（TemplateInChain），沒有一個樣式換範本，要一路走到底
        var (index, probe) = Build($"<Window {Ns}><Button x:Name=\"probe\" Style=\"{{StaticResource L0}}\"/></Window>",
            ("Themes/Pr.xaml", KeyedChain(copies: 3, levels: 16, target: "Button", lastSetter: null)));

        var watch = Stopwatch.StartNew();
        var t = index.TemplateOf(probe);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal(TemplateKind.Default, t.Kind);
    }

    [Fact]
    public void Template_alternatives_through_duplicated_styles_stay_exact()
    {
        // 最後一層每一份各換一個範本：每一層的候選都要合成同一組三個範本，不能因為記住答案而少掉或重複
        var template = "<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"Button\"><Border/></ControlTemplate></Setter.Value></Setter>";
        var (index, probe) = Build($"<Window {Ns}><Button x:Name=\"probe\" Style=\"{{StaticResource L0}}\"/></Window>",
            ("Themes/Pr.xaml", KeyedChain(copies: 3, levels: 16, target: "Button", lastSetter: template)));

        var watch = Stopwatch.StartNew();
        var t = index.TemplateOf(probe);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal(TemplateKind.Custom, t.Kind);
        Assert.Equal(3, t.Alternatives!.Count);
    }

    /// <summary>K0 與 K1 各定義 <paramref name="copies"/> 份、互為基底：每條路徑都不重複，但路徑數是階乘級的。</summary>
    private static string DenseCycle(int copies)
    {
        var sb = new System.Text.StringBuilder($"<ResourceDictionary {Ns}>");
        for (var c = 0; c < copies; c++)
        {
            sb.Append("<Style x:Key=\"K0\" TargetType=\"Button\" BasedOn=\"{StaticResource K1}\"/>");
            sb.Append("<Style x:Key=\"K1\" TargetType=\"Button\" BasedOn=\"{StaticResource K0}\"/>");
        }
        return sb.Append("</ResourceDictionary>").ToString();
    }

    [Fact]
    public void A_small_cycle_of_duplicated_styles_keeps_its_answer()
    {
        // 環被切斷的地方是「這條路上沒人設定」：小的環照舊算到底，答案不變
        var (index, probe) = Build($"<Window {Ns}><Button x:Name=\"probe\" Style=\"{{StaticResource K0}}\"/></Window>",
            ("Themes/Cycle.xaml", DenseCycle(copies: 3)));
        Assert.Equal(ResolveKind.NotSet, index.ResolveEx(probe, "FontSize", inheritable: false).Kind);
        Assert.Equal(TemplateKind.Default, index.TemplateOf(probe).Kind);
    }

    [Fact]
    public void A_dense_cycle_of_duplicated_styles_gives_up_with_a_reason()
    {
        // ⚠ 互為基底的重複定義：記住算過的答案也沒用（每條路徑走過的樣式都不一樣），只能設上限。
        //   超過上限是「不知道」，不是「沒設定」—— 不能讓它默默變成預設值
        var (index, probe) = Build($"<Window {Ns}><Button x:Name=\"probe\" Style=\"{{StaticResource K0}}\"/></Window>",
            ("Themes/Cycle.xaml", DenseCycle(copies: 12)));

        var watch = Stopwatch.StartNew();
        var r = index.ResolveEx(probe, "FontSize", inheritable: false);
        var t = index.TemplateOf(probe);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal(ResolveKind.Unreadable, r.Kind);
        Assert.Contains("too many", r.Why);
        Assert.Equal(TemplateKind.Unknown, t.Kind);
        Assert.Contains("too many", t.Why);
    }

    [Theory]
    [InlineData("1x")]
    [InlineData(".x")]
    [InlineData("a:b")]
    public void A_property_name_that_is_not_an_xml_name_is_unreadable_not_a_crash(string property)
    {
        // ⚠ 資安稽核 F39：{TemplateBinding 1x} 的屬性名直接當成 XName → XmlException，整支工具當掉（坑 175 的同一類）
        var (index, probe) = Build($"<Window {Ns}><Button x:Name=\"probe\"/></Window>");
        var r = index.ResolveEx(probe, property, inheritable: false);
        Assert.Equal(ResolveKind.Unreadable, r.Kind);
    }

    [Fact]
    public void Many_siblings_do_not_make_inherited_font_lookup_quadratic()
    {
        // ⚠ 資安稽核 F34：每個位置往上找繼承的字型時，每一層都把所有子元素掃一遍（還每個都組一個字串）。
        //   兩萬個 TextBlock 放在同一個 StackPanel 裡：舊版是兩萬的平方
        const int n = 20_000;
        // 字型設在視窗上：每個位置都要先在 StackPanel 這一層確認「沒有本地值、沒有屬性元素、沒有行內樣式」才往上走
        var page = $"<Window {Ns} FontSize=\"13\"><StackPanel>" + string.Concat(Enumerable.Repeat("<TextBlock Text=\"a\"/>", n))
                   + "<TextBlock x:Name=\"probe\"/></StackPanel></Window>";
        var (index, probe) = Build(page);

        var watch = Stopwatch.StartNew();
        foreach (var el in probe.Parent!.Elements())
            Assert.Equal("13", index.ResolveEx(el, "FontSize", inheritable: true).Value);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [Fact]
    public void A_property_element_among_many_siblings_is_still_found()
    {
        // 快取不能改變答案：屬性元素寫在一大堆子元素的最後面、行內樣式也是
        var page = $"<Window {Ns}><StackPanel>" + string.Concat(Enumerable.Repeat("<TextBlock Text=\"a\"/>", 100))
                   + "<StackPanel.FontSize>13</StackPanel.FontSize>"
                   + "<StackPanel.Style><Style TargetType=\"StackPanel\"><Setter Property=\"Margin\" Value=\"4\"/></Style></StackPanel.Style>"
                   + "<TextBlock x:Name=\"probe\"/></StackPanel></Window>";
        var (index, probe) = Build(page);
        Assert.Equal(ResolveKind.Unreadable, index.ResolveEx(probe, "FontSize", inheritable: true).Kind);
        Assert.Equal("4", index.ResolveEx(probe.Parent!, "Margin", inheritable: false).Value);

        // 文件改了，快取要跟著作廢
        probe.Parent!.Elements().First(e => e.Name.LocalName == "StackPanel.FontSize").Remove();
        Assert.Equal(ResolveKind.NotSet, index.ResolveEx(probe, "FontSize", inheritable: true).Kind);
    }

    [Fact]
    public void An_element_with_many_attributes_does_not_make_every_lookup_linear()
    {
        // ⚠ 資安稽核 F49：根元素十萬個屬性、底下幾千個位置：每個位置每個字型屬性都把根元素的屬性從頭掃一遍
        const int attributes = 100_000, sites = 3_000;
        var attrs = string.Concat(Enumerable.Range(0, attributes).Select(i => $" a{i}=\"\""));
        var page = $"<Window {Ns}{attrs} xml:lang=\"de-DE\" FontSize=\"13\">" + string.Concat(Enumerable.Repeat("<TextBlock Text=\"a\"/>", sites))
                   + "<TextBlock x:Name=\"probe\"/></Window>";
        var (index, probe) = Build(page);

        var watch = Stopwatch.StartNew();
        foreach (var el in probe.Parent!.Elements())
        {
            var font = FontSpec.Read(index, el, MonoFamily, MonoSize);
            Assert.Equal(13, font.Size);
            Assert.Equal("de-DE", font.Language);
        }
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");

        // 屬性改了，快取要跟著作廢
        probe.Parent!.SetAttributeValue("FontSize", "15");
        Assert.Equal(15, FontSpec.Read(index, probe, MonoFamily, MonoSize).Size);
    }
}
