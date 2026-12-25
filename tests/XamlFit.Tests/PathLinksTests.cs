using XamlFit.Core;
using XamlFit.Core.Xaml;

namespace XamlFit.Tests;

/// <summary>
/// 2026-12-25 稽核 F14、F16、F21、F33、F37：起點（掃描根、resx 資料夾、設定檔、度量檔、報告的路徑、上層的 props）是 checkout 裡的符號連結時不跟。
/// ⚠ Windows 上建立符號連結需要開發人員模式或提升權限。建不起來時**這幾條沒有真的測到連結** ——
///   照 <see cref="SymlinkTests"/> 的做法說出來，不靜靜地通過（xunit 2.x 沒有 Assert.Skip，不為此加套件）。Linux／macOS 的 CI 建得起來。
/// </summary>
public class PathLinksTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("xf-links").FullName;
    private readonly string _outside = Directory.CreateTempSubdirectory("xf-links-outside").FullName;

    public void Dispose()
    {
        foreach (var d in new[] { _root, _outside })
            try { Directory.Delete(d, true); } catch { }
    }

    private static bool TryLink(Func<FileSystemInfo> create, string what)
    {
        try { create(); return true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            Console.Error.WriteLine($"PathLinksTests: 這台機器建不了符號連結（{ex.GetType().Name}），「{what}」沒有被真的驗證到。要驗請在 Linux CI 上跑。");
            return false;
        }
    }

    // ───── 不需要連結就測得到的：一般的路徑答案不變 ─────

    [Fact]
    public void Ordinary_paths_have_no_link()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src", "App"));
        File.WriteAllText(Path.Combine(_root, "src", "App", "a.xaml"), "<Root/>");

        Assert.Null(PathLinks.FirstLink(Path.Combine(_root, "src", "App"), _root));
        Assert.Null(PathLinks.FirstLink(Path.Combine(_root, "src", "App", "a.xaml"), _root));
        Assert.Null(PathLinks.FirstLink(Path.Combine(_root, "src", "App") + Path.DirectorySeparatorChar, _root));
        Assert.Null(PathLinks.FirstLink(_root, _root));
        // 不存在的路徑不是連結（讓呼叫端照原本的方式說「找不到」）
        Assert.Null(PathLinks.FirstLink(Path.Combine(_root, "missing", "x.json"), _root));
        // anchor 外面的路徑只看它自己
        Assert.Null(PathLinks.FirstLink(_outside, _root));
        Assert.True(PathLinks.IsPlainFile(Path.Combine(_root, "src", "App", "a.xaml")));
        Assert.False(PathLinks.IsPlainFile(Path.Combine(_root, "src", "App")));
        Assert.False(PathLinks.IsPlainFile(Path.Combine(_root, "missing.props")));
    }

    [Fact]
    public void Ancestor_props_files_that_are_plain_files_are_still_read()
    {
        // 上層的 Directory.Packages.props 照讀（中央套件管理）—— 只有連結才跳過
        var app = Path.Combine(_root, "src", "App");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(_root, "Directory.Packages.props"),
            """<Project><ItemGroup><PackageVersion Include="MahApps.Metro" Version="2.4.10" /></ItemGroup></Project>""");
        Assert.Contains("2.4.10", XamlScanner.PackageVersions(app, "MahApps.Metro"));
    }

    // ───── 要建得起連結才測得到的 ─────

    [Fact]
    public void A_linked_scan_root_or_a_linked_folder_above_it_is_reported()
    {
        Directory.CreateDirectory(Path.Combine(_outside, "App"));
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        var linkedRoot = Path.Combine(_root, "src", "App");
        if (!TryLink(() => Directory.CreateSymbolicLink(linkedRoot, Path.Combine(_outside, "App")), "連結的掃描根")) return;
        Assert.Equal(linkedRoot, PathLinks.FirstLink(linkedRoot, _root));

        // 上面那一層是連結：底下每一層都在連結的另一邊，報的是最上面那個
        var linkedParent = Path.Combine(_root, "lib");
        if (!TryLink(() => Directory.CreateSymbolicLink(linkedParent, _outside), "連結的上層資料夾")) return;
        Assert.Equal(linkedParent, PathLinks.FirstLink(Path.Combine(linkedParent, "App"), _root));
    }

    [Fact]
    public void A_report_path_that_is_a_link_is_reported_even_when_it_dangles()
    {
        var target = Path.Combine(_outside, "npm");   // 不存在：File.WriteAllText 會跟著連結把它建出來
        var report = Path.Combine(_root, "fit.sarif");
        if (!TryLink(() => File.CreateSymbolicLink(report, target), "懸空的報告連結")) return;
        Assert.Equal(report, PathLinks.FirstLink(report, _root));
        Assert.True(PathLinks.IsLink(report));
        Assert.False(PathLinks.IsPlainFile(report));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void An_ancestor_props_file_that_is_a_link_is_not_read()
    {
        var app = Path.Combine(_root, "src", "App");
        Directory.CreateDirectory(app);
        var outsideProps = Path.Combine(_outside, "p.props");
        File.WriteAllText(outsideProps,
            """<Project><ItemGroup><PackageVersion Include="MahApps.Metro" Version="9.9.9" /></ItemGroup></Project>""");
        if (!TryLink(() => File.CreateSymbolicLink(Path.Combine(_root, "src", "Directory.Build.props"), outsideProps), "連結的上層 props")) return;
        Assert.DoesNotContain("9.9.9", XamlScanner.PackageVersions(app, "MahApps.Metro"));
    }
}
