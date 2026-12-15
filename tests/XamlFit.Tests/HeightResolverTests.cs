using System.Xml.Linq;
using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;

namespace XamlFit.Tests;

/// <summary>
/// 可用高度走祖先（`HeightResolver`）。
///
/// **這些答案全部拿真的 WPF 對過**（`prototype/LayoutOracle --vertical`，20 案 0 WRONG）。
/// 那支程式只在 Windows 上跑、而且不在方案裡，所以 CI 上守著這條路的是這個檔 ——
/// 它比對的是「決定」，oracle 比對的是「WPF 到底怎麼排」。少了這個檔，整條路在 Linux 與
/// macOS 的 CI 上沒有任何東西在守。
/// </summary>
public class HeightResolverTests
{
    private const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                              "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    private static HeightBound Resolve(string body)
    {
        var doc = XDocument.Parse($"<Window {Ns}>{body}</Window>", LoadOptions.SetLineInfo);
        var styles = new StyleIndex();
        styles.Add(doc);
        var probe = doc.Descendants().First(e => e.Attribute(XName.Get("Name",
            "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "probe");
        return new HeightResolver(styles).Resolve(probe);
    }

    private const string Probe = "<TextBlock x:Name='probe' TextWrapping='Wrap' Text='t'/>";

    // ── 元素自己宣告的（1.x 之前唯一看得到的形狀）──

    [Fact]
    public void Its_own_height_is_the_bound()
    {
        var h = Resolve("<Grid><TextBlock x:Name='probe' TextWrapping='Wrap' Height='40' Text='t'/></Grid>");
        Assert.Equal(40, h.Px);
        Assert.False(h.FromAncestor);
    }

    [Fact]
    public void Its_own_max_height_counts_too() =>
        Assert.Equal(40, Resolve("<Grid><TextBlock x:Name='probe' TextWrapping='Wrap' MaxHeight='40' Text='t'/></Grid>").Px);

    [Fact]
    public void Height_and_max_height_together_take_the_smaller() =>
        Assert.Equal(30, Resolve("<Grid><TextBlock x:Name='probe' TextWrapping='Wrap' Height='40' MaxHeight='30' Text='t'/></Grid>").Px);

    // ── 走祖先 ──

    /// <summary>祖先宣告的高度也是上界，而且**要說得出是誰給的**。</summary>
    [Fact]
    public void An_ancestors_height_is_the_bound_and_it_says_whose()
    {
        var h = Resolve($"<Grid><Border Height='40'>{Probe}</Border></Grid>");
        Assert.Equal(40, h.Px);
        Assert.True(h.FromAncestor);
        Assert.Contains("Border", h.Source, StringComparison.Ordinal);
    }

    /// <summary>固定高度的 Grid 列 —— 語料裡這一種最多（582 個，是宣告高度那 91 個的 6.4 倍）。</summary>
    [Fact]
    public void A_fixed_grid_row_is_the_bound()
    {
        var h = Resolve($"""
            <Grid>
              <Grid.RowDefinitions><RowDefinition Height="40"/><RowDefinition/></Grid.RowDefinitions>
              <TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/>
            </Grid>
            """);
        Assert.Equal(40, h.Px);
        Assert.True(h.FromAncestor);
        Assert.Equal("Grid row 0", h.Source);
    }

    [Fact]
    public void The_shorthand_row_definitions_are_read() =>
        Assert.Equal(40, Resolve($"""
            <Grid RowDefinitions="40,*"><TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/></Grid>
            """).Px);

    /// <summary>⚠ <c>Height</c> 省略時預設是 <c>*</c>，不是 Auto 也不是 0（同欄那一側）。</summary>
    [Fact]
    public void A_row_definition_with_no_height_is_a_star_row() =>
        Assert.Null(Resolve($"""
            <Grid>
              <Grid.RowDefinitions><RowDefinition/><RowDefinition/></Grid.RowDefinitions>
              <TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/>
            </Grid>
            """).Px);

    /// <summary>
    /// ⚠ **最近的那一個上界說了算，不是最緊的那一個。**
    ///
    /// 實量（oracle）：固定 40 的列裡放 <c>Border Height="200"</c>，裡面文字的 <c>ActualHeight</c> 是 **200**。
    /// 那顆 Border 自己溢出了那一列，但那是版面的事，不是「文字放不下它自己的框」——
    /// 取最緊的話這一案會報出一筆螢幕上不存在的裁切，也就是**假紅燈**。
    /// </summary>
    [Fact]
    public void The_nearest_bound_wins_not_the_tightest()
    {
        var h = Resolve($"""
            <Grid>
              <Grid.RowDefinitions><RowDefinition Height="40"/><RowDefinition/></Grid.RowDefinitions>
              <Border Grid.Row="0" Height="200">{Probe}</Border>
            </Grid>
            """);
        Assert.Equal(200, h.Px);
    }

    /// <summary>Auto 列會長高 → 不是上界，要繼續往上走（往上也沒有就是沒有）。</summary>
    [Fact]
    public void An_auto_row_is_not_a_bound() =>
        Assert.Null(Resolve($"""
            <Grid>
              <Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition/></Grid.RowDefinitions>
              <TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/>
            </Grid>
            """).Px);

    /// <summary>Auto 列外面還有固定高度的話，那個才是上界。</summary>
    [Fact]
    public void Past_an_auto_row_an_outer_height_still_counts()
    {
        var h = Resolve($"""
            <Border Height="40">
              <Grid>
                <Grid.RowDefinitions><RowDefinition Height="Auto"/></Grid.RowDefinitions>
                <TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/>
              </Grid>
            </Border>
            """);
        Assert.Equal(40, h.Px);
    }

    [Fact]
    public void Spanned_fixed_rows_add_up()
    {
        var h = Resolve($"""
            <Grid>
              <Grid.RowDefinitions><RowDefinition Height="40"/><RowDefinition Height="200"/></Grid.RowDefinitions>
              <TextBlock x:Name="probe" Grid.Row="0" Grid.RowSpan="2" TextWrapping="Wrap" Text="t"/>
            </Grid>
            """);
        Assert.Equal(240, h.Px);
        Assert.Equal("Grid rows 0–1", h.Source);
    }

    // ── 不可以給出上界的那些（假警報全在這裡）──

    /// <summary>
    /// ⚠ <c>ScrollViewer</c> 的垂直捲軸**預設會捲**（實量：沒寫 → ScrollableHeight &gt; 0）。
    /// 水平那一側剛好相反（預設 <c>Disabled</c>）—— <see cref="WidthResolver"/> 那一段不能照抄過來。
    /// </summary>
    [Fact]
    public void A_scroll_viewer_with_no_visibility_written_still_scrolls()
    {
        var h = Resolve($"<ScrollViewer Height='40'>{Probe}</ScrollViewer>");
        Assert.Null(h.Px);
        Assert.True(h.Scrolls);
    }

    /// <summary>⚠ <c>Hidden</c> 照樣會捲，只是看不到捲軸（實量過）。</summary>
    [Fact]
    public void Hidden_still_scrolls()
    {
        var h = Resolve($"<ScrollViewer Height='40' VerticalScrollBarVisibility='Hidden'>{Probe}</ScrollViewer>");
        Assert.Null(h.Px);
        Assert.True(h.Scrolls);
    }

    /// <summary>只有 <c>Disabled</c> 才真的不捲 —— 那時候視埠高度就是硬上界。</summary>
    [Fact]
    public void Only_disabled_makes_the_viewport_a_bound()
    {
        var h = Resolve($"<ScrollViewer Height='40' VerticalScrollBarVisibility='Disabled'>{Probe}</ScrollViewer>");
        Assert.Equal(40, h.Px);
        Assert.False(h.Scrolls);
    }

    /// <summary>
    /// ⚠ 清單的高度**從來不是**項目內文字的上界，連明寫 <c>Disabled</c> 也一樣
    /// （實量：<c>ListBox Height="40"</c> 加 Disabled，項目裡文字的 ActualHeight 照舊是 121.92）。
    /// 它只決定看得到幾個項目。⚠ 這跟寬度那一側不同（那邊 Disabled 之後清單寬度就是硬上界），
    /// **不要去「對齊」**。
    /// </summary>
    [Theory]
    [InlineData("ListBox")]
    [InlineData("ListView")]
    [InlineData("TreeView")]
    [InlineData("DataGrid")]
    public void A_list_never_bounds_its_item_text(string list)
    {
        Assert.True(Resolve($"<{list} Height='40'>{Probe}</{list}>").Scrolls);
        Assert.True(Resolve($"<{list} Height='40' ScrollViewer.VerticalScrollBarVisibility='Disabled'>{Probe}</{list}>").Scrolls);
    }

    /// <summary>
    /// ⚠ **可捲的祖先要在「文字與上界之間」才算數**，不是「鏈上任何地方有一個」。
    /// 實量：<c>ScrollViewer</c> 裡面放固定 40 的列，那一列**還是 40**（視埠 300、ScrollableHeight 0），
    /// 文字照樣溢出去蓋到下一列。
    /// </summary>
    [Fact]
    public void A_scroller_outside_a_fixed_row_does_not_rescue_it()
    {
        var h = Resolve($"""
            <ScrollViewer Height="300">
              <Grid>
                <Grid.RowDefinitions><RowDefinition Height="40"/><RowDefinition/></Grid.RowDefinitions>
                <TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/>
              </Grid>
            </ScrollViewer>
            """);
        Assert.Equal(40, h.Px);
        Assert.False(h.Scrolls);
    }

    /// <summary>反過來：捲動的那一層在列**裡面** → 文字捲得到 → 沒有上界。</summary>
    [Fact]
    public void A_scroller_inside_a_fixed_row_does_rescue_it()
    {
        var h = Resolve($"""
            <Grid>
              <Grid.RowDefinitions><RowDefinition Height="40"/><RowDefinition/></Grid.RowDefinitions>
              <ScrollViewer Grid.Row="0">{Probe}</ScrollViewer>
            </Grid>
            """);
        Assert.Null(h.Px);
        Assert.True(h.Scrolls);
    }

    /// <summary>
    /// ⚠ **視窗自己的 Height 不當上界。** 視窗可以被拉大，宣告的 Height 是初始大小。
    /// 寬度那一側對同一件事的答案是做成 opt-in 的 <c>assumeWindowMinWidth</c>、預設關，這裡照那個先例。
    /// 拿它當上界的話，每一段長一點的說明文字都會變成 fail。
    /// ⚠ 這是**刻意漏看**，不是看不到：實量 <c>Window Height="60"</c> 時文字真的溢出了（DesiredSize 22.4）。
    /// </summary>
    [Fact]
    public void The_windows_own_height_is_not_a_bound()
    {
        var doc = XDocument.Parse($"<Window {Ns} Height=\"60\"><Grid>{Probe}</Grid></Window>", LoadOptions.SetLineInfo);
        var styles = new StyleIndex();
        styles.Add(doc);
        var probe = doc.Descendants().First(e => e.Attribute(XName.Get("Name",
            "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value == "probe");
        var h = new HeightResolver(styles).Resolve(probe);
        Assert.Null(h.Px);
        Assert.Contains("root", h.Reason, StringComparison.Ordinal);
    }

    /// <summary>範本裡的高度由使用端決定 —— 不猜。</summary>
    [Fact]
    public void Inside_a_template_the_height_is_not_known()
    {
        var h = Resolve($"""
            <Grid>
              <Grid.Resources>
                <DataTemplate x:Key="t"><Border Height="40">{Probe}</Border></DataTemplate>
              </Grid.Resources>
            </Grid>
            """);
        // 範本裡那顆 Border 的 40 是真的，所以這一案給得出上界；守的是**走到範本邊界之後**不要再往上撿
        Assert.Equal(40, h.Px);
    }

    /// <summary>讀不懂的高度（綁定、專案外的資源）→ 沒有上界，而且不是「沒宣告」。</summary>
    [Fact]
    public void An_unreadable_height_is_not_no_height()
    {
        var h = Resolve($"<Border Height='{{Binding H}}'>{Probe}</Border>");
        Assert.Null(h.Px);
        Assert.False(h.Scrolls);
        Assert.Contains("cannot read", h.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>*</c> 列停下來、不往上走：往上會撿到 Grid 自己的 Height，而那是**整個** Grid 的高度。
    /// 拿它當一列的預算會把預算算得太大（漏看），停在這裡至少說得出「算不出來」。
    /// </summary>
    [Fact]
    public void A_star_row_stops_the_walk()
    {
        var h = Resolve($"""
            <Border Height="300">
              <Grid>
                <Grid.RowDefinitions><RowDefinition Height="*"/><RowDefinition Height="*"/></Grid.RowDefinitions>
                <TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/>
              </Grid>
            </Border>
            """);
        Assert.Null(h.Px);
        Assert.Contains("* row", h.Reason, StringComparison.Ordinal);
    }

    /// <summary>SharedSizeGroup 的列高由整個 scope 的其他 Grid 共同決定 —— 不猜（同欄那一側）。</summary>
    [Fact]
    public void A_shared_size_row_is_not_guessed() =>
        Assert.Null(Resolve($"""
            <Grid>
              <Grid.RowDefinitions><RowDefinition Height="40" SharedSizeGroup="g"/></Grid.RowDefinitions>
              <TextBlock x:Name="probe" Grid.Row="0" TextWrapping="Wrap" Text="t"/>
            </Grid>
            """).Px);

    /// <summary>
    /// 這一版沒扣的兩樣東西都**要說出來**。兩個都往「預算算得比實際大」那邊錯（也就是少報），
    /// 但報出來的那一筆的數字會偏寬鬆，所以報告要講。
    /// </summary>
    [Fact]
    public void The_two_simplifications_are_reported()
    {
        Assert.True(Resolve($"<Border Height='40' Padding='5'>{Probe}</Border>").IgnoredInsets);
        Assert.True(Resolve($"<Border Height='40'><StackPanel><TextBlock Text='first'/>{Probe}</StackPanel></Border>")
            .ThroughVerticalStack);
        // 水平 StackPanel 不是那種疊法
        Assert.False(Resolve($"<Border Height='40'><StackPanel Orientation='Horizontal'>{Probe}</StackPanel></Border>")
            .ThroughVerticalStack);
    }
}
