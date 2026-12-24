using XamlFit.Core.Xaml;

namespace XamlFit.Core.Analysis;

public sealed record ResourceAuditResult(
    IReadOnlyList<FitFinding> Findings,
    IReadOnlyList<string> InputErrors,
    IReadOnlyList<string> Incomplete,
    int ComparedTables);

/// <summary>Checks .resx families without text sites or font metrics.</summary>
public static class ResourceAudit
{
    private static readonly StringComparer CultureComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <param name="exclude">
    /// 跟 check 的 <c>--exclude</c>／設定檔 <c>exclude</c> 同一個語意：相對於 <paramref name="directories"/>
    /// 裡那一個資料夾、前面加 <c>/</c> 的路徑包含這段字（不分大小寫）就不讀。
    /// ⚠ 2026-12-24 稽核之前這裡寫死 <c>[]</c>：設定檔的 exclude 讀進來了、卻沒有傳到這裡，
    ///   <c>--exclude</c> 在命令列上則是 exit 2。
    /// </param>
    public static ResourceAuditResult Analyze(
        string root, IReadOnlyList<string> directories, IReadOnlyList<string> expectedCultures,
        IReadOnlyList<string>? exclude = null)
    {
        string Relative(string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

        var findings = new List<FitFinding>();
        var inputErrors = new List<string>();
        var incomplete = new List<string>();
        var files = new SortedSet<string>(PathComparer);
        foreach (var directory in directories.Select(Path.GetFullPath).Distinct(PathComparer))
        {
            if (!Directory.Exists(directory))
            {
                incomplete.Add($"{Relative(directory)}: resource directory is missing or inaccessible");
                continue;
            }

            var discovered = XamlScanner.EnumerateFiltered(directory, ".resx", exclude ?? [],
                dir => incomplete.Add($"{Relative(dir)}: cannot list resource directory")).ToArray();
            if (discovered.Length == 0)
                incomplete.Add($"{Relative(directory)}: no .resx files found");
            files.UnionWith(discovered);
        }

        var families = new Dictionary<string, List<CultureStrings>>(PathComparer);
        foreach (var file in files)
        {
            var (family, culture) = ResxReader.ResourceIdentity(file);
            if (ResxReader.ReadFile(file, culture) is not { } table)
            {
                inputErrors.Add($"{Relative(file)}: cannot read .resx file (expected valid XML with a <root> element)");
                continue;
            }

            if (!families.TryGetValue(family, out var tables))
                families[family] = tables = [];
            tables.Add(table);
        }

        // A broken file is an input error. It must not masquerade as a missing translation.
        if (inputErrors.Count > 0 || incomplete.Count > 0)
            return new(findings, inputErrors, incomplete, 0);

        var expected = expectedCultures.Select(c => c.Replace('_', '-')).Distinct(CultureComparer).ToArray();
        var compared = 0;
        var missingFiles = 0;
        foreach (var (family, tables) in families)
        {
            if (tables.All(t => t.Values.Count == 0)) continue; // No strings to translate (e.g. icons).

            var byCulture = tables.ToLookup(t => t.Culture, CultureComparer);
            var duplicates = byCulture.Where(g => g.Count() > 1).ToArray();
            foreach (var duplicate in duplicates)
                incomplete.Add($"{Relative(family)}: multiple [{duplicate.Key}] .resx files: " +
                    string.Join(", ", duplicate.Select(t => Relative(t.File))));
            if (duplicates.Length > 0) continue;

            var referenceCulture = TranslationCompleteness.ReferenceCulture(byCulture.Select(g => g.Key));
            if (referenceCulture is null || byCulture[referenceCulture].Single().Values.Count == 0)
            {
                incomplete.Add($"{Relative(family)}: cannot pair resource family with a neutral, en-US or en source containing strings");
                continue;
            }

            var reference = byCulture[referenceCulture].Single();
            var targets = expected.Length > 0 ? expected : byCulture.Select(g => g.Key);
            var selected = new List<CultureStrings> { reference };
            foreach (var culture in targets.Where(c => !CultureComparer.Equals(c, referenceCulture)))
            {
                if (byCulture[culture].SingleOrDefault() is { } translation)
                {
                    selected.Add(translation);
                    continue;
                }

                missingFiles++;
                findings.Add(new FitFinding
                {
                    Kind = FitKind.MissingResourceFile,
                    Severity = FitSeverity.Warn,
                    Key = Relative(family),
                    Culture = culture,
                    Text = "",
                    Site = Relative(reference.File),
                    LimitPx = 0,
                    ActualPx = 0,
                    Warning = $"no .resx file in this family for expected culture {culture}",
                });
            }

            compared += selected.Count - 1;
            findings.AddRange(TranslationCompleteness.Analyze(selected, [], Relative, resourceOnly: true));
        }

        if (compared == 0 && missingFiles == 0 && incomplete.Count == 0)
            incomplete.Add("no resource translations to compare; use --culture or configure cultures to check for missing files");

        return new(findings, inputErrors, incomplete, compared);
    }
}
