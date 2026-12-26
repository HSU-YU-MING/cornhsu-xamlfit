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

    // ───── 沒指定 anchor：目前的資料夾與 checkout（PR #76 的自動安全審查） ─────

    /// <summary>資料夾連結：先試符號連結，Windows 上建不了時改用 junction（不需要權限，LinkTarget 一樣看得到）。</summary>
    private static bool TryDirLink(string link, string target, string what)
    {
        try { Directory.CreateSymbolicLink(link, target); return true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            if (OperatingSystem.IsWindows())
            {
                using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
                {
                    ArgumentList = { "/c", "mklink", "/J", link, target },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                })!;
                p.WaitForExit();
                if (p.ExitCode == 0 && Directory.Exists(link)) return true;
            }
            Console.Error.WriteLine($"PathLinksTests: 這台機器建不了資料夾連結，「{what}」沒有被真的驗證到。");
            return false;
        }
    }

    [Fact]
    public void A_report_beside_the_working_directory_in_the_checkout_is_checked_from_the_checkout()
    {
        // Action 的 working-directory: sub 配 --sarif ../reports/r.json：路徑在目前的資料夾外面，以前只看最後一段
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        var cwd = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;
        var reports = Path.Combine(_root, "reports");
        if (!TryDirLink(reports, _outside, "checkout 裡的報告資料夾連結")) return;

        Assert.Equal(reports, PathLinks.FirstLinkFrom(Path.Combine(reports, "r.json"), cwd));
    }

    [Fact]
    public void Without_a_checkout_a_path_outside_the_working_directory_only_checks_itself()
    {
        // 找不到 .git：不知道那些資料夾是誰放的（macOS 的 /tmp），照舊只看最後一段
        var cwd = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;
        var reports = Path.Combine(_root, "reports");
        if (!TryDirLink(reports, _outside, "checkout 外的報告資料夾連結")) return;

        Assert.Null(PathLinks.FirstLinkFrom(Path.Combine(reports, "r.json"), cwd));
    }

    [Fact]
    public void A_plain_checkout_has_no_link_from_anywhere()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        var cwd = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;
        Directory.CreateDirectory(Path.Combine(_root, "reports"));

        Assert.Null(PathLinks.FirstLinkFrom(Path.Combine(_root, "reports", "r.json"), cwd));
        Assert.Equal((_root, (string?)null, (string?)null), PathLinks.CheckoutAbove(Path.Combine(_root, "reports", "r.json")));
        Assert.Equal((_root, (string?)null, (string?)null), PathLinks.CheckoutAbove(_root));
    }

    [Fact]
    public void A_link_above_the_checkout_does_not_drop_the_checkout_anchor()
    {
        // 第二輪審查：自架 runner 把工作資料夾放在機器層級的連結底下。第一版碰到連結就放棄 checkout，
        // 退回只看最後一段 —— checkout 裡 PR 放的 reports 連結又查不到了
        var work = Directory.CreateDirectory(Path.Combine(_outside, "work")).FullName;
        var real = Directory.CreateDirectory(Path.Combine(work, "App")).FullName;
        Directory.CreateDirectory(Path.Combine(real, ".git"));
        Directory.CreateDirectory(Path.Combine(real, "sub"));
        var elsewhere = Directory.CreateDirectory(Path.Combine(_outside, "elsewhere")).FullName;
        var machine = Path.Combine(_root, "machine");
        if (!TryDirLink(machine, work, "checkout 上面的機器層級連結")) return;
        if (!TryDirLink(Path.Combine(real, "reports"), elsewhere, "checkout 裡的報告資料夾連結")) return;
        var checkout = Path.Combine(machine, "App");

        Assert.Equal((checkout, (string?)null, (string?)null), PathLinks.CheckoutAbove(Path.Combine(checkout, "reports", "r.json"), Path.Combine(checkout, "sub")));
        // 不知道目前的資料夾：那個連結來路不明，照樣找到 checkout、同時回報它
        Assert.Equal((checkout, machine, (string?)null), PathLinks.CheckoutAbove(Path.Combine(checkout, "reports", "r.json")));
        Assert.Equal(Path.Combine(checkout, "reports"),
            PathLinks.FirstLinkFrom(Path.Combine(checkout, "reports", "r.json"), Path.Combine(checkout, "sub")));
    }

    [Fact]
    public void A_checkout_under_a_link_that_is_not_above_the_working_directory_reports_the_link()
    {
        // 第三、四輪審查：連結不在目前的資料夾上面，就可能是 PR 放的。底下找到 checkout 時不能把它當錨點（那個連結就查不到了）
        Directory.CreateDirectory(Path.Combine(_outside, "sub", ".git"));
        var cwd = Directory.CreateDirectory(Path.Combine(_root, "cwd")).FullName;
        var link = Path.Combine(_root, "lnk");
        if (!TryDirLink(link, _outside, "不在目前資料夾上面的連結")) return;

        Assert.Equal((Path.Combine(link, "sub"), link, (string?)null), PathLinks.CheckoutAbove(Path.Combine(link, "sub", "r.json"), cwd));
        Assert.Equal(link, PathLinks.FirstLinkFrom(Path.Combine(link, "sub", "r.json"), cwd));   // checkout 在來路不明的連結底下：報連結
    }

    [Fact]
    public void A_physical_working_directory_does_not_turn_a_machine_link_into_a_silent_pass()
    {
        // 第四輪審查：Linux 的目前資料夾是實體路徑，路徑卻照連結那邊寫 —— 「連結在不在目前資料夾上面」對不上，不能退回只看最後一段
        var work = Directory.CreateDirectory(Path.Combine(_outside, "work")).FullName;
        var real = Directory.CreateDirectory(Path.Combine(work, "App")).FullName;
        Directory.CreateDirectory(Path.Combine(real, ".git"));
        var physicalCwd = Directory.CreateDirectory(Path.Combine(real, "sub")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(_outside, "elsewhere")).FullName;
        var machine = Path.Combine(_root, "machine");
        if (!TryDirLink(machine, work, "checkout 上面的機器層級連結")) return;
        if (!TryDirLink(Path.Combine(real, "reports"), elsewhere, "checkout 裡的報告資料夾連結")) return;

        Assert.NotNull(PathLinks.FirstLinkFrom(Path.Combine(machine, "App", "reports", "r.json"), physicalCwd));
    }

    [Theory]
    [InlineData(@"\\server\share\x", true)]
    [InlineData("//server/share/x", true)]
    [InlineData(@"\\?\UNC\server\share", true)]
    [InlineData("//?/UNC/server/share", true)]
    [InlineData(@"\??\UNC\server\share", true)]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\server\share", true)]
    [InlineData(@"\??\GLOBALROOT\Device\Mup\server\share", true)]
    [InlineData(@"\\.\pipe\x", true)]
    [InlineData(@"C:\work", false)]
    [InlineData("/data/work", false)]
    [InlineData("../elsewhere", false)]
    public void Remote_link_targets_are_recognised(string target, bool remote) =>
        Assert.Equal(remote, PathLinks.IsRemoteTarget(target));

    [Fact]
    public void Finding_the_checkout_does_not_look_through_a_link()
    {
        // 連結的另一邊有 .git：不能把它當成 checkout（那是 PR 放的連結，從下往上用 Directory.Exists 問就穿過去了）
        Directory.CreateDirectory(Path.Combine(_outside, ".git"));
        var link = Path.Combine(_root, "lnk");
        if (!TryDirLink(link, _outside, "通往有 .git 的資料夾的連結")) return;

        Assert.Equal(((string?)null, link, (string?)null), PathLinks.CheckoutAbove(Path.Combine(link, "r.json")));
        Assert.Equal(((string?)null, (string?)null, (string?)null), PathLinks.CheckoutAbove(link));
    }

    // ───── 2026-12-26 攻擊面分析 F101：自動找到的設定檔不准指到 checkout 外面 ─────

    [Fact]
    public void The_checkout_of_a_path_is_the_outermost_folder_with_git()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        Directory.CreateDirectory(Path.Combine(_root, "src", "App", ".git"));   // 子模組：最外層的才是 checkout
        var app = Directory.CreateDirectory(Path.Combine(_root, "src", "App", "Views")).FullName;

        Assert.Equal(_root, PathLinks.CheckoutOf(app), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(_root, PathLinks.CheckoutOf(Path.Combine(app, "missing.json")), StringComparer.OrdinalIgnoreCase);
        Assert.Null(PathLinks.CheckoutOf(_outside));   // 沒有 .git：不知道邊界在哪，閘門什麼都不擋
    }

    [Fact]
    public void Inside_is_judged_on_whole_path_segments()
    {
        var repo = Path.Combine(_root, "repo");
        Assert.True(PathLinks.IsInside(repo, repo));
        Assert.True(PathLinks.IsInside(repo, Path.Combine(repo, "a", "..", "b", "x.json")));   // ../ 在 checkout 裡面照收
        Assert.False(PathLinks.IsInside(repo, Path.Combine(repo, "..", "other", "x.json")));
        Assert.False(PathLinks.IsInside(repo, repo + "2"));                                     // 前綴相同的兄弟資料夾不算
        Assert.False(PathLinks.IsInside(repo, Path.GetPathRoot(repo)!));
        Assert.Equal(OperatingSystem.IsWindows(), PathLinks.IsInside(repo, repo.ToUpperInvariant()));
    }

    // ───── 2026-12-26 攻擊面分析 F201–F204：命令列點名的輸入檔 ─────

    [Fact]
    public void A_plain_input_file_has_no_link()
    {
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        Directory.CreateDirectory(Path.Combine(_root, "build"));
        File.WriteAllText(Path.Combine(_root, "build", "xamlfit-baseline.json"), "{}");

        Assert.Null(PathLinks.InputLinkFrom(Path.Combine(_root, "build", "xamlfit-baseline.json"), _root, _root));
        Assert.Null(PathLinks.InputLinkFrom(Path.Combine(_root, "build", "missing.json"), null, _root));
    }

    [Fact]
    public void An_input_file_through_a_link_in_the_checkout_is_reported()
    {
        // README 的 Action 範例：baseline 是 commit 在 repo 裡的檔。PR 把它所在的資料夾換成連結（Windows 上用 junction 驗）
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        var cwd = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;   // working-directory: sub
        File.WriteAllText(Path.Combine(_outside, "x.json"), "{}");
        var build = Path.Combine(_root, "build");
        if (!TryDirLink(build, _outside, "checkout 裡的輸入資料夾連結")) return;

        Assert.Equal(build, PathLinks.InputLinkFrom(Path.Combine(build, "x.json"), null, cwd));
    }

    [Fact]
    public void An_input_file_through_a_link_under_the_working_directory_is_reported_without_a_checkout()
    {
        File.WriteAllText(Path.Combine(_outside, "x.json"), "{}");
        var conf = Path.Combine(_root, "conf");
        if (!TryDirLink(conf, _outside, "目前資料夾底下的輸入資料夾連結")) return;

        Assert.Equal(conf, PathLinks.InputLinkFrom(Path.Combine(conf, "x.json"), null, _root));
    }

    [Fact]
    public void An_input_file_through_a_link_under_the_scan_root_is_reported_without_a_checkout()
    {
        // 掃描根不在目前的資料夾裡、也沒有 .git：從掃描根以下每一層都查
        File.WriteAllText(Path.Combine(_outside, "x.json"), "{}");
        var cwd = Directory.CreateDirectory(Path.Combine(_outside, "cwd")).FullName;
        var scanRoot = Directory.CreateDirectory(Path.Combine(_root, "App")).FullName;
        var conf = Path.Combine(scanRoot, "conf");
        if (!TryDirLink(conf, _outside, "掃描根底下的輸入資料夾連結")) return;

        Assert.Equal(conf, PathLinks.InputLinkFrom(Path.Combine(conf, "x.json"), scanRoot, cwd));
        // 同一個路徑，不說掃描根在哪：它整個在三者外面 → 照舊跟著走
        Assert.Null(PathLinks.InputLinkFrom(Path.Combine(conf, "x.json"), null, cwd));
    }

    [Fact]
    public void A_link_entirely_outside_the_scan_root_the_working_directory_and_the_checkout_is_followed()
    {
        // 維護者定的：不是 repo 放的連結照舊跟著走（輸出那邊的 FirstLink 連路徑自己是連結也擋，這裡不擋）
        var cwd = Directory.CreateDirectory(Path.Combine(_outside, "cwd")).FullName;
        var target = Directory.CreateDirectory(Path.Combine(_outside, "target")).FullName;
        var linked = Path.Combine(_root, "linked");
        if (!TryDirLink(linked, target, "三者外面的連結")) return;

        Assert.Equal(linked, PathLinks.FirstLinkFrom(linked, cwd));
        Assert.Null(PathLinks.InputLinkFrom(linked, null, cwd));
        Assert.Null(PathLinks.InputLinkFrom(Path.Combine(linked, "x.json"), null, cwd));
    }

    // ───── 第五輪審查：連結一跳接一跳 ─────

    /// <summary>測試用的「網路上」：Windows 上建不了指向 UNC 的連結（junction 不能指向網路），拿一個本機資料夾的名字代替。</summary>
    private static bool FakeRemote(string target) => target.Contains("remote-share", StringComparison.Ordinal);

    [Fact]
    public void A_local_link_that_leads_to_a_remote_link_reports_the_remote_one()
    {
        // 先是本機的連結，往下一層是連到網路上的連結。以前回報（並重新問）的是第一個，它是本機的 → 放行，接著就穿過第二個連出去了
        var cwd = Directory.CreateDirectory(Path.Combine(_root, "cwd")).FullName;
        var mid = Directory.CreateDirectory(Path.Combine(_outside, "mid")).FullName;
        var share = Directory.CreateDirectory(Path.Combine(_outside, "remote-share")).FullName;
        var hop = Path.Combine(_root, "hop");
        if (!TryDirLink(hop, mid, "第一跳（本機）")) return;
        if (!TryDirLink(Path.Combine(mid, "x"), share, "第二跳（當成網路上）")) return;
        var second = Path.Combine(hop, "x");

        Assert.Equal(((string?)null, hop, second), PathLinks.CheckoutAbove(Path.Combine(second, "r.json"), cwd, FakeRemote));
        Assert.Equal(second, PathLinks.FirstLinkFrom(Path.Combine(second, "r.json"), cwd, FakeRemote));
    }

    [Fact]
    public void A_link_whose_target_goes_through_a_remote_link_is_remote()
    {
        // 目標的字面是本機的路徑，但那條路徑上有一層是連到網路上的連結
        var share = Directory.CreateDirectory(Path.Combine(_outside, "remote-share", "sub")).FullName;
        var via = Path.Combine(_outside, "via");
        if (!TryDirLink(via, Path.GetDirectoryName(share)!, "目標路徑上的連結（當成網路上）")) return;
        var link = Path.Combine(_root, "lnk");
        if (!TryDirLink(link, Path.Combine(via, "sub"), "指向那條路徑的連結")) return;

        Assert.False(FakeRemote(new FileInfo(link).LinkTarget!));   // 只看這一跳是看不出來的
        Assert.True(PathLinks.IsRemoteLink(link, FakeRemote));
        Assert.False(PathLinks.IsRemoteLink(link));                 // 真的判斷：兩跳都是本機的
    }

    // ───── 第六輪審查：走法本身（假的檔案系統，每個平台都跑得到） ─────

    private static readonly string Fs = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "xf-fake-fs"));
    private static string F(params string[] parts) => Path.Combine([Fs, .. parts]);

    private static PathLinks.LinkWalk FakeWalk(Dictionary<string, string> links, Func<string, bool> remote) =>
        new(p => links.TryGetValue(p, out var t) ? t : null, remote, null);

    [Fact]
    public void A_relative_target_reached_through_a_link_is_resolved_from_the_real_folder()
    {
        // hop → Fs/a/b/mid；mid/x → ../share（相對）。實體上是 Fs/a/b/share；照寫出來的 hop/x 解會是 Fs/share（看起來不是網路上）
        var share = F("a", "b", "share");
        var links = new Dictionary<string, string>
        {
            [F("hop")] = F("a", "b", "mid"),
            [F("a", "b", "mid", "x")] = Path.Combine("..", "share"),
        };
        Assert.Null(FakeWalk(links, t => t.StartsWith(share, StringComparison.Ordinal)).Physical(F("hop", "x", "r.json")));
        // 第七輪審查：Windows 可能照寫出來的資料夾解（Fs/hop/../share = Fs/share）。兩種走到不同的地方 → 當成會連出去
        Assert.Null(FakeWalk(links, _ => false).Physical(F("hop", "x", "r.json")));
    }

    [Fact]
    public void A_relative_target_without_dot_dot_through_a_link_resolves_the_same_both_ways()
    {
        var links = new Dictionary<string, string>
        {
            [F("hop")] = F("a", "b", "mid"),
            [F("a", "b", "mid", "x")] = "sibling",
        };
        Assert.Equal(F("a", "b", "mid", "sibling", "r.json"), FakeWalk(links, _ => false).Physical(F("hop", "x", "r.json")));
    }

    [Fact]
    public void A_relative_target_is_also_resolved_from_the_folder_as_written()
    {
        // 實體的資料夾解出來是本機、寫出來的那個解出來是網路上：照樣拒絕
        var links = new Dictionary<string, string>
        {
            [F("hop")] = F("a", "b", "mid"),
            [F("a", "b", "mid", "x")] = Path.Combine("..", "s"),
        };
        Assert.Null(FakeWalk(links, t => t.StartsWith(F("s"), StringComparison.Ordinal)).Physical(F("hop", "x", "r.json")));
    }

    [Fact]
    public void Dot_dot_after_a_link_is_asked_both_ways()
    {
        // z → Fs/hop/../y。POSIX 在實體路徑上退一層（Fs/a/b/y），GetFullPath 照字面先消掉（Fs/y）—— 兩邊都要問
        var links = new Dictionary<string, string>
        {
            [F("hop")] = F("a", "b", "mid"),
            [F("z")] = F("hop", "..", "y"),
        };
        var physical = F("a", "b", "y");
        var lexical = F("y");
        Assert.Null(FakeWalk(links, t => t.StartsWith(physical, StringComparison.Ordinal)).Physical(F("z", "r.json")));
        Assert.Null(FakeWalk(links, t => t.StartsWith(lexical, StringComparison.Ordinal)).Physical(F("z", "r.json")));
        // 兩種都是本機、但走到不同的地方：不知道作業系統用哪一個，當成會連出去
        Assert.Null(FakeWalk(links, _ => false).Physical(F("z", "r.json")));
    }

    [Fact]
    public void Each_link_is_read_once_however_often_the_targets_pass_it()
    {
        // L0 → Fs/L1/x、L1 → Fs/L2/x …：每一層的目標都要走兩種解法、各經過下一層一次。沒有快取的話是 2^20 次
        var links = new Dictionary<string, string>();
        for (var i = 0; i < 20; i++) links[F("L" + i)] = F("L" + (i + 1), "x");
        var walk = FakeWalk(links, _ => false);

        Assert.NotNull(walk.Physical(F("L0", "r.json")));
        Assert.True(walk.Reads < 100, $"讀了 {walk.Reads} 次");
    }

    [Fact]
    public void Too_many_links_count_as_remote()
    {
        var links = new Dictionary<string, string>();
        for (var i = 0; i <= PathLinks.LinkWalk.MaxLinks; i++) links[F("L" + i)] = F("L" + (i + 1));
        Assert.Null(FakeWalk(links, _ => false).Physical(F("L0", "r.json")));
    }

    [Fact]
    public void Dot_dot_after_any_followed_link_is_refused_even_when_every_answer_is_local()
    {
        // hop → Fs/a/b/mid（絕對），接著寫 hop/../y：兩種解法都是本機、而且只問到一種結果也一樣拒絕
        var links = new Dictionary<string, string> { [F("hop")] = F("a", "b", "mid") };
        Assert.Null(FakeWalk(links, _ => false).Physical(F("hop", "..", "y", "r.json")));
        // 沒有穿過連結的 .. 照常
        Assert.Equal(F("y", "r.json"), FakeWalk(links, _ => false).Physical(F("a", "..", "y", "r.json")));
    }

    [Theory]
    [InlineData("x.", true)]
    [InlineData("x ", true)]
    [InlineData("CON", true)]
    [InlineData("nul.txt", true)]
    [InlineData("Aux .log", true)]
    [InlineData("COM1", true)]
    [InlineData("lpt\u00B9", true)]
    [InlineData("CONOUT$", true)]
    [InlineData("COM0", false)]
    [InlineData("console", false)]
    [InlineData(".git", false)]
    [InlineData("..", false)]
    [InlineData("a.b", false)]
    public void Segments_that_win32_rewrites_are_recognised(string segment, bool rewrites) =>
        Assert.Equal(rewrites, PathLinks.Win32Rewrites(segment));

    [Fact]
    public void On_windows_a_path_win32_would_rewrite_is_refused()
    {
        if (!OperatingSystem.IsWindows()) return;
        var none = new Dictionary<string, string>();
        Assert.Null(FakeWalk(none, _ => false).Physical(F("share.", "r.json")));
        Assert.Null(FakeWalk(none, _ => false).Physical(F("NUL", "r.json")));
        Assert.Equal(F("share", "r.json"), FakeWalk(none, _ => false).Physical(F("share", "r.json")));
    }

    [Theory]
    [InlineData(@"\??\C:\work", @"C:\work")]
    [InlineData(@"\??\c:", @"c:\")]
    [InlineData(@"\??\unc\server\share", @"\??\unc\server\share")]
    [InlineData(@"\??\Global\Z:\x", @"\??\Global\Z:\x")]
    [InlineData(@"\??\Volume{01234567-89ab-cdef-0123-456789abcdef}\x", @"\??\Volume{01234567-89ab-cdef-0123-456789abcdef}\x")]
    [InlineData(@"\Device\Mup\server\share", @"\Device\Mup\server\share")]
    public void Only_drive_letter_nt_targets_are_turned_into_win32_paths(string nt, string expected) =>
        Assert.Equal(expected, PathLinks.FromNtTarget(nt));

    [Theory]
    [InlineData(@"\??\unc\server\share")]
    [InlineData(@"\??\Global\Z:\x")]
    [InlineData(@"\??\Volume{01234567-89ab-cdef-0123-456789abcdef}\x")]
    [InlineData(@"\Device\Mup\server\share")]
    public void Nt_targets_that_are_not_a_local_drive_are_remote(string nt) =>
        Assert.True(PathLinks.IsRemoteTarget(PathLinks.FromNtTarget(nt)));

    [Fact]
    public void A_real_junction_is_read_from_its_raw_reparse_data()
    {
        if (!OperatingSystem.IsWindows()) return;
        var target = Directory.CreateDirectory(Path.Combine(_root, "real-target")).FullName;
        var link = Path.Combine(_root, "real-junction");
        if (!TryDirLink(link, target, "真的 junction")) return;
        Assert.Equal(target, PathLinks.ReadLink(link), StringComparer.OrdinalIgnoreCase);
        Assert.Null(PathLinks.ReadLink(target));
        Assert.Null(PathLinks.ReadLink(Path.Combine(_root, "does-not-exist")));
        Assert.False(PathLinks.IsRemoteLink(link));
    }

    [Fact]
    public void On_windows_only_local_drives_are_local()
    {
        if (!OperatingSystem.IsWindows()) return;
        var system = Path.GetPathRoot(Environment.SystemDirectory)![0];
        Assert.False(PathLinks.IsRemoteTarget($@"{system}:\work"));
        Assert.False(PathLinks.IsRemoteTarget($@"\\?\{system}:\work"));
        // 沒有這一顆（網路磁碟機在這裡也是同一條路：DriveType 不是本機的就不算本機）
        var free = "ZYXWVUTSRQPONMLKJIHGFEDCBA".FirstOrDefault(l => !PathLinks.IsLocalDrive(l) && new DriveInfo(l.ToString()).DriveType == DriveType.NoRootDirectory);
        if (free == default) return;
        Assert.True(PathLinks.IsRemoteTarget($@"{free}:\work"));
        Assert.True(PathLinks.IsRemoteTarget($@"\??\{free}:\work"));
    }
}
