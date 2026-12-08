using XamlFit.Core.Analysis;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

public class ResourceAuditTests
{
    private const string Source = """
        <root>
          <data name="Count"><value>{0} of {1}</value></data>
        </root>
        """;

    [Theory]
    [InlineData("pt_BR", "pt-BR")]
    [InlineData("sr_SP", "sr-SP")]
    [InlineData("zh-Hant", "zh-Hant")]
    public void Dotted_family_names_and_legacy_culture_tags_work_without_culture_data(string suffix, string culture)
    {
        var dir = TempProject(("My.App.Strings.resx", Source), ($"My.App.Strings.{suffix}.RESX", "<root/>"));
        try
        {
            var result = ResourceAudit.Analyze(dir, [dir], [culture]);
            Assert.Empty(result.InputErrors);
            Assert.Empty(result.Incomplete);
            Assert.Equal(1, result.ComparedTables);
            var finding = Assert.Single(result.Findings);
            Assert.Equal(FitKind.MissingTranslation, finding.Kind);
            Assert.Equal(culture, finding.Culture);
            Assert.Equal("My.App.Strings.resx:2", finding.Site);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void A_family_cannot_borrow_a_translation_or_placeholder_contract_from_another_family()
    {
        var dir = TempProject(
            ("A/Strings.resx", Source), ("A/Strings.ja.resx", "<root/>"),
            ("B/Strings.resx", Source.Replace("{0} of {1}", "{0}")),
            ("B/Strings.ja.resx", Source.Replace("{0} of {1}", "{1}")));
        try
        {
            var result = ResourceAudit.Analyze(dir, [dir, Path.Combine(dir, "A")], []);
            Assert.Empty(result.InputErrors);
            Assert.Empty(result.Incomplete);
            Assert.Equal(2, result.ComparedTables);
            Assert.Collection(result.Findings,
                finding =>
                {
                    Assert.Equal(FitKind.MissingTranslation, finding.Kind);
                    Assert.Equal("A/Strings.resx:2", finding.Site);
                },
                finding =>
                {
                    Assert.Equal(FitKind.PlaceholderMismatch, finding.Kind);
                    Assert.Equal(FitSeverity.Fail, finding.Severity);
                    Assert.Equal("B/Strings.ja.resx:2", finding.Site);
                });
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void Ambiguous_culture_aliases_make_the_family_untrustworthy()
    {
        var dir = TempProject(("Strings.resx", Source), ("Strings.pt_BR.resx", Source), ("Strings.pt-BR.resx", Source));
        try
        {
            var result = ResourceAudit.Analyze(dir, [dir], []);
            Assert.Empty(result.InputErrors);
            Assert.Empty(result.Findings);
            var diagnostic = Assert.Single(result.Incomplete);
            Assert.Contains("Strings.pt_BR.resx", diagnostic);
            Assert.Contains("Strings.pt-BR.resx", diagnostic);
        }
        finally { Cleanup(dir); }
    }
}
