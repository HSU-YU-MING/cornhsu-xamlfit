using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using XamlFit.Core.Analysis;
using XamlFit.Core.Fonts;
using XamlFit.Core.Report;
using XamlFit.Core.Xaml;

namespace XamlFit.Tests;

/// <summary>
/// 2026-12-25 稽核：PR 控制得到的輸入讓工具當掉、卡住或吃光記憶體的那幾條（F35、F42、F33 的讀檔上限）。
/// 每一條都先確認正常大小的輸入答案沒變，再確認灌大的輸入有上限。
/// </summary>
public class ScanLimitsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("xf-limits").FullName;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ───── F35：中文翻譯的樣式回溯到逾時，以前整支工具當掉 ─────

    /// <summary>
    /// Markdown 摘要那一句有 8 個洞。把它的分隔符號照順序重複很多次、結尾又對不上（不是 %），
    /// 回溯引擎要試每一種切法 —— 比對逾時（1 秒）丟 RegexMatchTimeoutException。洞吃的是字型名、檔名這些掃描來的字。
    /// </summary>
    private static string Pathological(int blocks)
    {
        var sb = new StringBuilder("x");
        for (var i = 0; i < blocks; i++)
            sb.Append(" · **a fail**, a warn, a info · a measurement(s) of a site(s) in a XAML file(s) · resolution a");
        return sb.Append(')').ToString();
    }

    [Fact]
    public void The_pathological_line_really_times_out_the_pattern()
    {
        // 這條確認下面那條測到的是真的逾時，不是一個本來就很快的字串（不然 catch 拿掉也照樣綠）
        var pattern = @"\A" + string.Join("(.+?)",
            "@ · **@ fail**, @ warn, @ info · @ measurement(s) of @ site(s) in @ XAML file(s) · resolution @%".Split('@').Select(Regex.Escape)) + @"\z";
        var re = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
        Assert.Throws<RegexMatchTimeoutException>(() => re.IsMatch(Pathological(60)));
    }

    [Fact]
    public void A_translation_that_times_out_falls_back_to_english_instead_of_crashing()
    {
        var line = Pathological(60);
        var sw = Stopwatch.StartNew();
        Assert.False(Zh.TryNote(line, out var zh));
        Assert.Equal(line, zh);
        Assert.Equal(line, Zh.Note(line));
        Assert.Equal(line, Lang.ZhHant.Note(line));
        // 第一條逾時就停，不再試剩下的樣式：兩次呼叫（TryNote、Note、Lang.Note）各最多一秒多
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), $"took {sw.Elapsed}");

        // 正常的句子照樣翻
        Assert.True(Zh.TryNote("✅ **PASS**", out var pass));
        Assert.Equal("✅ **通過**", pass);
    }

    [Fact]
    public void A_warning_that_times_out_falls_back_to_english_instead_of_crashing()
    {
        var warning = Pathological(60);
        Assert.Equal(warning, Zh.Message(warning));
    }

    // ───── F42：漏鍵是「語言數 × 來源鍵數」筆，以前沒有上限 ─────

    private static CultureStrings Table(string culture, int keys, string file) =>
        new(culture, Enumerable.Range(0, keys).ToDictionary(i => $"K{i:D6}", i => $"Text {i}"), file);

    [Fact]
    public void Missing_keys_under_the_cap_are_listed_one_by_one_as_before()
    {
        var findings = TranslationCompleteness.Analyze(
            [Table(ResxReader.NeutralCulture, 50, "Strings.resx"), new CultureStrings("de", new Dictionary<string, string>(), "Strings.de.resx")],
            [], f => f);
        Assert.Equal(50, findings.Count(f => f.Kind == FitKind.MissingTranslation));
        Assert.DoesNotContain(findings, f => f.Key == TranslationCompleteness.UnlistedKey);
        Assert.All(findings, f => Assert.Equal("no value in the de string table, so WPF shows the source text", f.Warning));
    }

    [Fact]
    public void Missing_keys_past_the_cap_become_one_finding_per_language()
    {
        var keys = TranslationCompleteness.MaxMissingListedPerCulture + 123;
        var findings = TranslationCompleteness.Analyze(
            [Table(ResxReader.NeutralCulture, keys, "Strings.resx"),
             new CultureStrings("de", new Dictionary<string, string> { ["K000000"] = "x" }, "Strings.de.resx")],
            [], f => f);

        var missing = findings.Where(f => f.Kind == FitKind.MissingTranslation).ToList();
        Assert.Equal(TranslationCompleteness.MaxMissingListedPerCulture + 1, missing.Count);
        var rest = Assert.Single(missing, f => f.Key == TranslationCompleteness.UnlistedKey);
        Assert.Equal(FitSeverity.Warn, rest.Severity);   // 同一級：--fail-on warn 的答案不變
        Assert.Equal("de", rest.Culture);
        Assert.StartsWith($"{keys - 1 - TranslationCompleteness.MaxMissingListedPerCulture} more key(s) have no value in the de string table", rest.Warning);
        // 說明那一句有中文（ChineseTests 掃原始碼也會擋，這裡再走一次真的組出來的字）
        Assert.True(Zh.TryMessage(rest.Warning!, out var zh));
        Assert.DoesNotContain("string table", zh, StringComparison.Ordinal);
    }

    [Fact]
    public void Many_languages_share_one_overall_cap()
    {
        // 十萬個鍵 × 二十個一鍵的語言 = 兩百萬筆，以前每一筆都是一個物件加一份 JSON
        var tables = new List<CultureStrings> { Table(ResxReader.NeutralCulture, 100_000, "Strings.resx") };
        for (var i = 0; i < 20; i++)
            tables.Add(new CultureStrings($"x{i:D2}", new Dictionary<string, string> { ["Other"] = "x" }, $"Strings.x{i:D2}.xaml"));

        var findings = TranslationCompleteness.Analyze(tables, [], f => f);
        var missing = findings.Where(f => f.Kind == FitKind.MissingTranslation).ToList();
        Assert.Equal(TranslationCompleteness.MaxMissingListed, missing.Count(f => f.Key != TranslationCompleteness.UnlistedKey));
        Assert.Equal(20, missing.Count(f => f.Key == TranslationCompleteness.UnlistedKey));   // 每個語言都講得出還有多少
    }

    // ───── F47 的殘留：1 MB 的 xmlns 讓每一次查表都雜湊整個字串 ─────

    [Fact]
    public void A_huge_namespace_is_not_a_wpf_namespace_and_costs_nothing_to_rule_out()
    {
        Assert.True(XamlFit.Core.Layout.ChromeTable.IsWpfNamespace("http://schemas.microsoft.com/winfx/2006/xaml/presentation"));
        Assert.True(XamlFit.Core.Layout.ChromeTable.IsWpfNamespace(""));
        var huge = "http://schemas.microsoft.com/winfx/2006/xaml/presentation" + new string('x', 1 << 20);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 10_000; i++) Assert.False(XamlFit.Core.Layout.ChromeTable.IsWpfNamespace(huge));
        // 以前每一次都雜湊 1 MB：一萬次是好幾秒；先比長度是幾毫秒
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
    }

    // ───── F33：度量檔讀檔（壓縮前）也有上限 ─────

    [Fact]
    public void A_plain_metrics_file_larger_than_the_cap_is_refused_before_it_is_read_whole()
    {
        var path = Path.Combine(_dir, "big.json");
        File.WriteAllBytes(path, new byte[300 * 1024]);
        var error = Assert.Throws<InvalidDataException>(() => MetricsFile.ReadText(path, maxDecompressedBytes: 256 * 1024));
        Assert.Contains("larger than", error.Message, StringComparison.Ordinal);
        Assert.Equal(300 * 1024, MetricsFile.ReadText(path, maxDecompressedBytes: 512 * 1024).Length);
    }
}
