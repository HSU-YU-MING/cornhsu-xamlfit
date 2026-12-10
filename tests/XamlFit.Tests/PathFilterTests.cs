using XamlFit.Core.Layout;
using XamlFit.Core.Xaml;

namespace XamlFit.Tests;

/// <summary>
/// --only 的縮小語意（<see cref="ScanResult.Only"/>）。四件套對齊那一項的核心。
///
/// 守的不是「篩得掉」，是**篩掉之後不會變成假通過，也不會變成假乾淨**：
///   1. 有檔案歸屬的東西跟著縮（文字位置、解析失敗、非 WPF 的檔、UseLayoutRounding）。
///   2. 盲區清單**不縮**（缺的字型、外部佈景、字串表）—— 少看一個資料夾不會讓缺的字型變齊，
///      而縮小「工具沒看到什麼」會讓人把「沒分析」讀成「沒問題」。
///   3. FilesScanned 不縮：它的意思是「掃過幾個檔」，而它真的掃了那麼多。
///   4. 對不到任何檔要回報，呼叫端才能當成 exit 2 —— 不然路徑打錯會落到 exit 3
///      （「結果不可信」），看起來像專案沒有文字，而不是旗標打錯。
/// </summary>
public class PathFilterTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "xamlfit-only-root");

    private static TextSite Site(string file) => new()
    {
        File = file,
        Line = 1,
        Element = "TextBlock",
        Source = TextSource.Literal,
        Text = "hi",
        Width = new AvailableWidth(WidthStatus.Known, 100, "Grid", 1, false, ""),
    };

    private static ScanResult Scan() => new(
        [Site("Views/Main.xaml"), Site("Views/Dialogs/Save.xaml"), Site("Legacy/Old.xaml")],
        FilesScanned: 4,
        ParseErrors: 2,
        ParseErrorFiles: ["Views/Broken.xaml", "Legacy/Broken.xaml"])
    {
        MissingFonts = ["Nope Sans"],
        LayoutRoundingFiles = ["Views/Main.xaml", "Legacy/Old.xaml"],
        ForeignFiles = [new ForeignFile("Legacy/Avalonia.axaml", "Avalonia")],
        ExternalThemes = [new ThemeUse("MahApps", "App.xaml", "application")],
        NeighbourTextUses = 3,
    };

    [Fact]
    public void Only_a_file_keeps_just_that_files_sites()
    {
        var r = Scan().Only(["Views/Main.xaml"], Root, out var unmatched);
        Assert.Empty(unmatched);
        Assert.Equal(["Views/Main.xaml"], r.Sites.Select(s => s.File));
    }

    [Fact] // 資料夾：底下全部，含更深的層
    public void Only_a_folder_keeps_everything_under_it()
    {
        var r = Scan().Only(["Views"], Root, out _);
        Assert.Equal(["Views/Main.xaml", "Views/Dialogs/Save.xaml"], r.Sites.Select(s => s.File));
    }

    [Fact] // 整段比對：Legacy 不會被 Leg 配到，Views 也不會配到 ViewsOld
    public void A_folder_name_matches_whole_segments_only()
    {
        var scan = new ScanResult([Site("Views/Main.xaml"), Site("ViewsOld/Main.xaml")], 2, 0, []);
        var r = scan.Only(["Views"], Root, out var unmatched);
        Assert.Empty(unmatched);
        Assert.Equal(["Views/Main.xaml"], r.Sites.Select(s => s.File));
    }

    [Fact]
    public void Several_onlys_are_unioned()
    {
        var r = Scan().Only(["Views/Main.xaml", "Legacy"], Root, out var unmatched);
        Assert.Empty(unmatched);
        Assert.Equal(["Views/Main.xaml", "Legacy/Old.xaml"], r.Sites.Select(s => s.File));
    }

    [Fact] // Windows 上 views\ 與 Views\ 是同一個目錄
    public void Matching_ignores_case()
    {
        var r = Scan().Only(["views/MAIN.XAML"], Root, out var unmatched);
        Assert.Empty(unmatched);
        Assert.Single(r.Sites);
    }

    [Fact] // shell 展開出來的完整路徑也要收
    public void An_absolute_path_under_the_root_is_accepted()
    {
        var r = Scan().Only([Path.Combine(Root, "Views", "Main.xaml")], Root, out var unmatched);
        Assert.Empty(unmatched);
        Assert.Single(r.Sites);
    }

    [Fact] // 有檔案歸屬的跟著縮
    public void The_file_attributed_lists_narrow_too()
    {
        var r = Scan().Only(["Views"], Root, out _);
        Assert.Equal(["Views/Broken.xaml"], r.ParseErrorFiles);
        Assert.Equal(1, r.ParseErrors);                                  // 計數跟著清單走,不會對不上
        Assert.Equal(["Views/Main.xaml"], r.LayoutRoundingFiles);
        Assert.Empty(r.ForeignFiles);                                    // 那個 .axaml 在 Legacy
    }

    [Fact] // ⚠ 這一條是重點：盲區清單不縮。少看一個資料夾不會讓缺的字型變齊,
           // 而縮小「工具沒看到什麼」會讓人把「沒分析」讀成「沒問題」
    public void The_blind_spot_lists_are_not_narrowed()
    {
        var r = Scan().Only(["Views/Main.xaml"], Root, out _);
        Assert.Equal(["Nope Sans"], r.MissingFonts);
        Assert.Single(r.ExternalThemes);
        Assert.Equal(3, r.NeighbourTextUses);
    }

    [Fact] // FilesScanned 的意思就是「掃過幾個檔」—— 它真的掃了那麼多,不能改小。
           // 所以 summary.files 會大於報告涵蓋的檔數,CLI 必須把 --only 印出來說明
    public void Files_scanned_still_counts_every_file_that_was_scanned()
    {
        var r = Scan().Only(["Views/Main.xaml"], Root, out _);
        Assert.Equal(4, r.FilesScanned);
    }

    [Fact] // 對不到就要回報：呼叫端靠這個把它變成 exit 2,而不是 0 個位置的 exit 3
    public void A_value_that_matches_nothing_is_reported()
    {
        var r = Scan().Only(["Views/Dialogs/Nope.xaml"], Root, out var unmatched);
        Assert.Equal(["Views/Dialogs/Nope.xaml"], unmatched);
        Assert.Empty(r.Sites);
    }

    [Fact] // 一個對到、一個沒對到：沒對到的照樣要講
    public void One_bad_value_among_good_ones_is_still_reported()
    {
        Scan().Only(["Views", "Nope"], Root, out var unmatched);
        Assert.Equal(["Nope"], unmatched);
    }
}
