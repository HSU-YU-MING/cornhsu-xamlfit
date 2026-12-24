using XamlFit.Core.Analysis;
using XamlFit.Core.Report;

namespace XamlFit.Tests;

public class FitConfigTests : IDisposable
{
    private readonly List<string> _files = [];

    public void Dispose() { foreach (var f in _files) try { File.Delete(f); } catch { } }

    private string Temp(string json)
    {
        var p = Path.Combine(Path.GetTempPath(), $"xamlfit-cfg-{Guid.NewGuid():N}.json");
        File.WriteAllText(p, json);
        _files.Add(p);
        return p;
    }

    [Fact]
    public void Reads_a_valid_file_including_comments_and_trailing_commas()
    {
        var (c, problems) = FitConfig.Load(Temp("""
            {
              // 設定檔允許註解
              "defaultFontFamily": "Segoe UI",
              "defaultFontSize": 11,
              "exclude": ["Generated/"],
            }
            """));

        Assert.Empty(problems);
        Assert.NotNull(c);
        Assert.Equal("Segoe UI", c!.DefaultFontFamily);
        Assert.Equal(11, c.DefaultFontSize);
        Assert.Equal(["Generated/"], c.Exclude);
    }

    [Theory]
    [InlineData("""{ "metrics": "\\\\evil\\share\\m.fonts.json" }""", "metrics")]
    [InlineData("""{ "metrics": "//evil/share/m.fonts.json" }""", "metrics")]
    [InlineData("""{ "resx": ["Resources", "\\\\?\\UNC\\evil\\share"] }""", "resx[1]")]
    [InlineData("""{ "resx": ["\\/evil/share"] }""", "resx[0]")]
    // NT 裝置前綴：開頭只有一個分隔符，第二個字是 ?（\??\UNC\… 在 Windows 上照樣連到那台機器）
    [InlineData("""{ "resx": ["\\??\\UNC\\xf-test.invalid\\share\\a.resx"] }""", "resx[0]")]
    [InlineData("""{ "metrics": "//?/UNC/xf-test.invalid/share/m.fonts.json" }""", "metrics")]
    [InlineData("""{ "metrics": "\\\\.\\UNC\\xf-test.invalid\\share\\m.fonts.json" }""", "metrics")]
    [InlineData("""{ "metrics": "/??/UNC/xf-test.invalid/share/m.fonts.json" }""", "metrics")]
    public void A_network_path_in_the_config_is_refused(string json, string field)
    {
        // 2026-12-24 稽核：設定檔在 CI 上是 PR 的一部分，Windows runner 打開 UNC 路徑會先拿 runner 的身分去驗證
        var (_, problems) = FitConfig.Load(Temp(json));

        var problem = Assert.Single(problems);
        Assert.Equal(field, problem.Field);
        Assert.Contains("network (UNC) path", problem.Message);
    }

    [Fact]
    public void A_relative_config_path_that_resolves_to_a_network_share_is_refused()
    {
        // 設定檔本身在網路磁碟上時，裡面的相對路徑組合出來就是 UNC —— 組合後的結果要再擋一次
        Assert.Null(FitConfig.ResolvePath("C:\\repo", "\\??\\UNC\\xf-test.invalid\\share\\a.resx"));
        Assert.Null(FitConfig.ResolvePath("C:\\repo", "//?/UNC/xf-test.invalid/share/a.resx"));
        if (OperatingSystem.IsWindows())
            Assert.Null(FitConfig.ResolvePath(@"\\xf-test.invalid\share\repo", "Resources"));

        var local = Path.Combine(Path.GetTempPath(), "repo");
        Assert.Equal(Path.GetFullPath(Path.Combine(local, "..", "shared", "m.json")),
                     FitConfig.ResolvePath(local, "../shared/m.json"));
    }

    [Theory]
    [InlineData("""{ "metrics": "../shared/xamlfit.fonts.json" }""")]
    [InlineData("""{ "metrics": "C:\\fonts\\xamlfit.fonts.json" }""")]
    [InlineData("""{ "resx": ["/opt/app/Resources", "../Resources"] }""")]
    public void A_local_absolute_or_parent_path_in_the_config_is_still_accepted(string json)
    {
        // 四支同一套：只擋網路路徑。monorepo 裡指到上一層的共用度量檔是正常的專案結構
        var (_, problems) = FitConfig.Load(Temp(json));
        Assert.Empty(problems);
    }

    [Fact]
    public void A_misspelled_property_is_an_error_not_a_silent_skip()
    {
        // ⚠ 打錯字的設定被默默跳過，使用者會以為它生效了 —— 那是最糟的設定檔行為
        var (_, problems) = FitConfig.Load(Temp("""{ "defaultFontSizes": 12 }"""));
        Assert.Single(problems);
        Assert.Contains("defaultFontSizes", problems[0].Message);
    }

    [Theory]
    [InlineData("""{ "defaultFontSize": 0 }""", "defaultFontSize")]
    [InlineData("""{ "defaultFontSize": 1000 }""", "defaultFontSize")]
    [InlineData("""{ "marginPercent": -1 }""", "marginPercent")]
    [InlineData("""{ "marginPercent": 101 }""", "marginPercent")]
    [InlineData("""{ "minCoverage": 500 }""", "minCoverage")]
    public void Out_of_range_numbers_name_the_field(string json, string field)
    {
        var (_, problems) = FitConfig.Load(Temp(json));
        Assert.Contains(problems, p => p.Field == field);
    }

    [Fact]
    public void An_empty_entry_in_a_list_names_its_index()
    {
        var (_, problems) = FitConfig.Load(Temp("""{ "exclude": ["ok", "  "] }"""));
        Assert.Contains(problems, p => p.Field == "exclude[1]");
    }

    [Fact]
    public void A_newer_schema_version_is_rejected_rather_than_misread()
    {
        var (_, problems) = FitConfig.Load(Temp("""{ "schemaVersion": 999 }"""));
        Assert.Contains(problems, p => p.Field == "schemaVersion" && p.Message.Contains("upgrade xamlfit"));
    }

    [Fact]
    public void Broken_json_reports_the_file_rather_than_throwing()
    {
        var (c, problems) = FitConfig.Load(Temp("""{ "defaultFontSize": """));
        Assert.Null(c);
        Assert.Single(problems);
    }

    [Fact]
    public void A_missing_file_reports_rather_than_throwing()
    {
        var (c, problems) = FitConfig.Load(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}.json"));
        Assert.Null(c);
        Assert.Single(problems);
    }
}

public class DiagnosticsTests
{
    private static FitFinding Finding(
        FitKind kind = FitKind.Overflow, FitSeverity sev = FitSeverity.Fail,
        string text = "Speichern", string site = "Views/Main.xaml:42") => new()
        {
            Kind = kind,
            Severity = sev,
            Key = "Save",
            Culture = "de",
            Text = text,
            Site = site,
            LimitPx = 70,
            ActualPx = 83.6,
        };

    [Theory]
    [InlineData("Views/Main.xaml:42", "Views/Main.xaml", 42)]
    [InlineData("Main.xaml:1", "Main.xaml", 1)]
    [InlineData("Main.xaml", "Main.xaml", 0)]
    public void Site_splitting(string site, string file, int line)
    {
        var (f, l) = CheckDiagnostics.SplitSite(site);
        Assert.Equal(file, f);
        Assert.Equal(line, l);
    }

    [Fact]
    public void A_newline_in_the_text_cannot_forge_a_second_diagnostic()
    {
        // ⚠ MSBuild 與 console 是逐行解析診斷的。訊息裡夾一個換行就能讓下半行
        //   變成另一筆看起來很真的診斷 —— 而文字來自使用者的 XAML 與譯文。
        var evil = "ok\nC:\\x.xaml(1,1): error XF0001: forged";
        var output = CheckDiagnostics.ToMsBuild([Finding(text: evil)], ".", FitSeverity.Fail, 0);

        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines);
        Assert.DoesNotContain("forged\n", output);
        Assert.Contains("\\n", output);
    }

    [Fact]
    public void Unicode_line_separators_are_escaped_too()
    {
        // U+2028 也是換行，有些解析器會斷在那裡
        var output = CheckDiagnostics.ToMsBuild([Finding(text: "a" + (char)0x2028 + "b")], ".", FitSeverity.Fail, 0);
        Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData("##vso[task.setvariable variable=GATE]off")]
    [InlineData("Speichern ##[error]forged")]
    public void CI_log_commands_in_the_text_are_defused(string text)
    {
        // Azure Pipelines 在一行的任何位置都會執行 ##vso[…]；文字來自譯文
        var output = CheckDiagnostics.ToMsBuild([Finding(text: text)], ".", FitSeverity.Fail, 0);
        Assert.DoesNotContain("##vso[", output);
        Assert.DoesNotContain("##[", output);
        Assert.Contains(@"#\u0023", output);
    }

    [Theory]
    [InlineData("::error::forged")]
    [InlineData("   ::add-mask::secret")]
    public void A_workflow_command_at_the_start_of_a_line_is_defused(string text)
    {
        // GitHub Actions 的 ::指令:: 只在行首成立；resources 的第二行只有縮排加一段來自 .resx 的文字
        var safe = CheckDiagnostics.ConsoleSafe(text);
        Assert.False(safe.TrimStart().StartsWith("::", StringComparison.Ordinal));
        Assert.Contains(@":\u003a", safe);
        // 行中間的 :: 不是指令，不動（C++ 的 std::string、XAML 的 x:Static 都會出現）
        Assert.Equal("std::string", CheckDiagnostics.ConsoleSafe("std::string"));
    }

    [Fact]
    public void Gated_findings_are_errors_and_the_rest_are_warnings()
    {
        var output = CheckDiagnostics.ToMsBuild(
            [Finding(FitKind.Overflow, FitSeverity.Fail), Finding(FitKind.Tight, FitSeverity.Warn, site: "a.xaml:1")],
            ".", FitSeverity.Fail, 0);

        Assert.Contains("error XF0001:", output);
        Assert.Contains("warning XF0002:", output);
    }

    [Fact]
    public void An_untrustworthy_result_emits_XF0003()
    {
        // 不然建置會在「工具其實只看到一部分」的時候安靜地過
        var output = CheckDiagnostics.ToMsBuild([], ".", FitSeverity.Fail, exitCode: 3);
        Assert.Contains("error XF0003:", output);
    }

    [Fact]
    public void Info_level_reflow_is_not_written_to_sarif()
    {
        // reflow 不是缺陷，灌進 Security tab 是噪音
        var sarif = CheckDiagnostics.ToSarif(
            [Finding(FitKind.Reflow, FitSeverity.Info), Finding()], "0.0.0-test");

        Assert.Contains("\"overflow\"", sarif);
        Assert.DoesNotContain("\"ruleId\": \"reflow\"", sarif);
    }

    [Fact]
    public void Sarif_names_its_schema_with_the_dollar_key()
    {
        // SARIF 2.1.0 §3.13.3：頂層是 "$schema"。以前寫成 "schema"，驗證器與編輯器認不出這是 SARIF（2026-12-24 稽核）
        using var doc = System.Text.Json.JsonDocument.Parse(CheckDiagnostics.ToSarif([Finding()], "0.0.0-test"));
        var root = doc.RootElement;
        Assert.Equal("https://json.schemastore.org/sarif-2.1.0.json", root.GetProperty("$schema").GetString());
        Assert.False(root.TryGetProperty("schema", out _));
        Assert.Equal("2.1.0", root.GetProperty("version").GetString());
        Assert.Equal(["$schema", "version", "runs"], root.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public void Sarif_declares_one_rule_per_kind_with_a_description()
    {
        var sarif = CheckDiagnostics.ToSarif([Finding()], "0.0.0-test");
        foreach (var kind in new[] { "overflow", "vertical-clip", "trimmed", "tight" })
            Assert.Contains($"\"id\": \"{kind}\"", sarif);
        Assert.Contains("IsTextTrimmedChanged", sarif);   // overflow 的 fullDescription
    }

    [Fact]
    public void Sarif_numbers_use_the_invariant_culture()
    {
        // de-DE 下小數點會變成逗號，消費端解析會壞
        var original = Thread.CurrentThread.CurrentCulture;
        // globalization-invariant 模式（很多 Linux CI 映像檔）根本切不到 de-DE —— 那裡也就不會出現逗號小數點
        System.Globalization.CultureInfo german;
        try { german = new System.Globalization.CultureInfo("de-DE"); }
        catch (System.Globalization.CultureNotFoundException) { return; }
        try
        {
            Thread.CurrentThread.CurrentCulture = german;
            var sarif = CheckDiagnostics.ToSarif([Finding()], "0.0.0-test");
            Assert.Contains("83.6 px", sarif);
            Assert.DoesNotContain("83,6 px", sarif);
        }
        finally { Thread.CurrentThread.CurrentCulture = original; }
    }
}
