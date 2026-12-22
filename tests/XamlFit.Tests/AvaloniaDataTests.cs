using System.Xml.Linq;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;

namespace XamlFit.Tests;

/// <summary>
/// 隨套件走的兩份 Avalonia 資料（ROADMAP 0.x 第 6 項的第一步）。都由 prototype/AvaloniaOracle 量出來；
/// 這裡守的是「讀得進來、而且讀進來的數字就是量到的那些」。分析怎麼用它們由 `AvaloniaMeasureTests` 守。
/// </summary>
public class AvaloniaDataTests
{
    private static readonly XNamespace Ava = "https://github.com/avaloniaui";
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void The_fluent_table_describes_avalonia_controls()
    {
        var t = ChromeTable.AvaloniaFluent();
        Assert.Equal("Avalonia", t.Platform);

        var button = t.Lookup(Ava + "Button");
        Assert.Equal(ChromeKind.Control, button.Kind);
        Assert.Equal(18, button.Chrome);                  // Padding 8,5,8,6 + BorderThickness 1
        Assert.Equal(InsetMode.Replace, button.PaddingMode);
        Assert.Equal(16, button.DefaultPadding);

        Assert.Equal(ChromeKind.NoTemplate, t.Lookup(Ava + "TextBlock").Kind);
        Assert.Equal(ChromeKind.NoTemplate, t.Lookup(Ava + "UniformGrid").Kind);
        Assert.Equal(64, t.MinWidthOf("TextBox"));
        Assert.Equal(78, t.HeaderChrome("Expander", wpf: true));
        Assert.Equal(0, t.WindowFrame);
        Assert.Equal(0, t.ScrollBarWidth);
    }

    /// <summary>兩份表不能互相收對方的元素：WPF 的 Button 跟 Avalonia 的 Button 外框不一樣（4 對 18）。</summary>
    [Fact]
    public void Each_table_refuses_the_other_frameworks_elements()
    {
        var ava = ChromeTable.AvaloniaFluent().Lookup(Wpf + "Button");
        Assert.Equal(ChromeKind.Unknown, ava.Kind);
        Assert.Contains("Avalonia", ava.Why);

        var wpf = ChromeTable.Builtin();
        Assert.Equal("WPF", wpf.Platform);
        Assert.Equal(ChromeKind.Unknown, wpf.Lookup(Ava + "Button").Kind);
        Assert.Equal(4, wpf.Lookup(Wpf + "Button").Chrome);
        Assert.Equal(16, wpf.WindowFrame);
    }

    /// <summary>
    /// Avalonia（Skia＋HarfBuzz、UseLayoutRounding）排出來的寬度，在 Windows、Ubuntu arm64／x64、macOS Intel 上逐字相同；
    /// XamlFit 用內嵌的 Inter 度量算的寬，**無條件進位到整數**之後要跟它一樣。數字是 AvaloniaOracle 第 3 段印的。
    /// </summary>
    [Theory]
    [InlineData(12, "OK", 17)]
    [InlineData(12, "Cancel", 40)]
    [InlineData(12, "Save changes", 80)]
    [InlineData(12, "Hello, World!", 72)]
    [InlineData(12, "The quick brown fox jumps over the lazy dog", 254)]
    [InlineData(12, "AVAWAY Tolerance 1234567890", 183)]
    [InlineData(12, "\u00DCn\u00EFc\u00F6d\u00E9 fa\u00E7ade \u2014 na\u00EFve", 139)]
    [InlineData(14, "OK", 20)]
    [InlineData(14, "Cancel", 46)]
    [InlineData(14, "Save changes", 93)]
    [InlineData(14, "Hello, World!", 84)]
    [InlineData(14, "The quick brown fox jumps over the lazy dog", 297)]
    [InlineData(14, "AVAWAY Tolerance 1234567890", 213)]
    [InlineData(14, "\u00DCn\u00EFc\u00F6d\u00E9 fa\u00E7ade \u2014 na\u00EFve", 162)]
    [InlineData(16, "OK", 23)]
    [InlineData(16, "Cancel", 53)]
    [InlineData(16, "Save changes", 106)]
    [InlineData(16, "Hello, World!", 96)]
    [InlineData(16, "The quick brown fox jumps over the lazy dog", 339)]
    [InlineData(16, "AVAWAY Tolerance 1234567890", 244)]
    [InlineData(16, "\u00DCn\u00EFc\u00F6d\u00E9 fa\u00E7ade \u2014 na\u00EFve", 185)]
    [InlineData(20, "OK", 29)]
    [InlineData(20, "Cancel", 66)]
    [InlineData(20, "Save changes", 132)]
    [InlineData(20, "Hello, World!", 120)]
    [InlineData(20, "The quick brown fox jumps over the lazy dog", 424)]
    [InlineData(20, "AVAWAY Tolerance 1234567890", 305)]
    [InlineData(20, "\u00DCn\u00EFc\u00F6d\u00E9 fa\u00E7ade \u2014 na\u00EFve", 231)]
    public void Embedded_inter_rounds_up_to_what_avalonia_lays_out(double size, string text, double avalonia)
    {
        var regular = MetricsFile.AvaloniaInter().ToMetrics()
            .Single(m => m.Family == "Inter" && m.Weight == 400 && m.Style == FontStyleKind.Normal);
        var m = TextMeasure.Measure(text, [regular], size);
        Assert.True(m.IsReliable, m.UnreliableReason);
        Assert.Equal(avalonia, Math.Ceiling(m.WidthPx));
    }

    [Fact]
    public void Embedded_inter_has_the_weights_avalonia_ships()
    {
        var faces = MetricsFile.AvaloniaInter().ToMetrics();
        Assert.All(faces, f => Assert.Equal("Inter", f.Family));
        Assert.Equal(6, faces.Count);
        Assert.Contains(faces, f => f.Weight == 700);
    }

    [Fact]
    public void Third_party_notices_cover_the_avalonia_data()
    {
        if (DataFileTests.RepoRoot() is not { } root) return;
        var notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("avalonia-inter.fonts.json.gz", notices);
        Assert.Contains("SIL Open Font License", notices);
        Assert.Contains("avalonia-fluent-chrome.json", notices);
    }
}
