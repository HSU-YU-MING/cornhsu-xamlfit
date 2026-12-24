using System.Text.RegularExpressions;
using XamlFit.Core.Analysis;

namespace XamlFit.Core.Xaml;

/// <summary>
/// WinUI 3／UWP 的 <c>.resw</c>：寫了 <c>x:Uid</c> 的元素，畫面上的字在執行期從這裡來（坑 201：.resw 的值蓋過 XAML 寫的字面值）。
///
/// ⚠ **.resw 屬於一個專案，不是整個 repo。** 執行期 <c>x:Uid="Save"</c> 查的是**那個 App 自己的** Resources.resw；
///   PowerToys 一個 repo 裡幾十個模組各有一份，同一個鍵在兩個模組可以是兩句不同的話。把它們併成一張表的話，
///   一個模組的字會拿另一個模組的譯文去量 —— 錯在哪一邊都說不準。所以 x:Uid 的資源鍵前面帶專案檔的相對路徑
///   （<c>src/App/App.csproj|Save.Content</c>），讀進來的 .resw 也照它所屬的專案（往上最近的專案檔）加同一個前綴。
///
/// 讀哪些：專案資料夾底下、不屬於更裡面另一個專案的 <c>Resources.resw</c>（MRT 的預設資源對應）。
/// <c>x:Uid="/Other/Key"</c> 指的別份 .resw 不讀，改寫時就說量不到（<see cref="WinUiRewrite"/>）。
/// 語言：檔名的 <c>lang-xx</c> 限定詞，否則上一層資料夾的名字（<c>Strings/en-US/Resources.resw</c>，大小寫不拘）；
/// 都沒有的是所有語言共用的那一份。專案的 <c>DefaultLanguage</c>（沒寫是 en-US）那一份就是來源語言。
/// </summary>
public sealed partial class XamlScanner
{
    /// <summary>x:Uid 的資源鍵裡，專案範圍與鍵之間的分隔字元。</summary>
    public const char UidScopeSeparator = '|';

    /// <summary>這一趟每個檔（相對路徑）的 x:Uid 範圍。WinUI 那幾趟才有。</summary>
    private Dictionary<string, string> _uidScopes = new(StringComparer.Ordinal);

    /// <summary>
    /// 找出這一趟的檔各屬於哪個專案、讀那些專案的 .resw。<paramref name="dialects"/> 是 null 的就是這一趟的檔。
    /// </summary>
    private void CollectResw(string root, List<string> rels, string?[] dialects,
        List<(string Rel, string Culture, Dictionary<string, string> Values)> stringTables)
    {
        _uidScopes = new(StringComparer.Ordinal);
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var projectOfDir = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var scopeOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? ProjectOf(string dir)
        {
            if (!projectOfDir.TryGetValue(dir, out var project)) projectOfDir[dir] = project = NearestProject(fullRoot, dir);
            return project;
        }

        for (var i = 0; i < rels.Count; i++)
        {
            if (dialects[i] is not null) continue;
            if (ProjectOf(Path.GetDirectoryName(Path.Combine(fullRoot, rels[i])) ?? fullRoot) is not { } project) continue;
            if (!scopeOf.TryGetValue(project, out var scope)) scopeOf[project] = scope = UidScope(Rel(fullRoot, project));
            _uidScopes[rels[i]] = scope;
        }
        if (scopeOf.Count == 0) return;

        // ⚠ 從掃描根列舉一次，不是從每個專案資料夾：--exclude 的路徑是相對掃描根比的（跟 XAML 一樣），
        //   從專案資料夾列舉的話使用者排除的資料夾照樣被讀。bin、obj、點開頭的資料夾與連結 EnumerateFiltered 本來就不進去。
        var defaultLanguage = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in EnumerateFiltered(fullRoot, ".resw", _options.ExcludeGlobs))
        {
            // 歸屬是往上最近的專案檔：巢狀專案的 .resw 不算外面那個的
            if (ProjectOf(Path.GetDirectoryName(file)!) is not { } owner || !scopeOf.TryGetValue(owner, out var scope)) continue;
            if (!defaultLanguage.TryGetValue(owner, out var source)) defaultLanguage[owner] = source = DefaultLanguageOf(fullRoot, owner) ?? "en-US";
            if (ReadResw(fullRoot, file, scope, source) is { } table) stringTables.Add(table);
        }
    }

    /// <summary>往上最近的 .csproj／.vbproj／.vcxproj（只在掃描根底下找）；沒有就是 null。</summary>
    private static string? NearestProject(string fullRoot, string dir)
    {
        bool Inside(string d) => string.Equals(d, fullRoot, StringComparison.OrdinalIgnoreCase)
            || d.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        try
        {
            for (var d = dir; d is not null && Inside(d); d = Path.GetDirectoryName(d))
                if (Directory.EnumerateFiles(d)
                        .Where(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                            || f.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase)
                            || f.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase))
                        .Order(StringComparer.Ordinal).FirstOrDefault() is { } project)
                    return project;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>範圍字串只留 <c>[\w./-]</c>：它要能放進 <c>{loc:Uid …}</c>，不能帶空白或大括號。</summary>
    internal static string UidScope(string projectRel) => UnsafeScopeChar().Replace(projectRel, "_");

    [GeneratedRegex(@"[^\w./-]")]
    private static partial Regex UnsafeScopeChar();

    private (string Rel, string Culture, Dictionary<string, string> Values)? ReadResw(
        string fullRoot, string file, string scope, string defaultLanguage)
    {
        // ⚠ 被掃的 repo 可能是陌生人的 PR：連結（junction、符號連結）指到哪裡都不讀
        if (Probe(fullRoot, file) != Reach.Safe) return null;
        if (ReswIdentity(file) is not { } id || !id.Map.Equals("Resources", StringComparison.OrdinalIgnoreCase)) return null;
        var culture = id.Culture is null || id.Culture.Equals(defaultLanguage, StringComparison.OrdinalIgnoreCase)
            ? ResxReader.NeutralCulture : id.Culture;
        // 讀不進來（不是 <root>、壞掉的 XML、DTD）：記下來，呼叫端當成不可信 —— 不能當成那個語言沒有字
        if (ResxReader.ReadFile(file, culture) is not { } table)
        {
            _unreadableStringTables.Add(new UnreadableStringTable(Rel(fullRoot, file), culture));
            return null;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in table.Values) values[scope + UidScopeSeparator + key] = value;
        return (Rel(fullRoot, file), culture, values);
    }

    /// <summary>專案檔的 <c>&lt;DefaultLanguage&gt;</c>（SafeXml 讀；讀不了、沒寫是 null）。</summary>
    private static string? DefaultLanguageOf(string fullRoot, string project)
    {
        if (Probe(fullRoot, project) != Reach.Safe) return null;
        try
        {
            var value = SafeXml.Load(project).Descendants().FirstOrDefault(e => e.Name.LocalName == "DefaultLanguage")?.Value.Trim();
            return value is { Length: > 0 } && Language(value) is { } tag ? tag : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// 一份 .resw 是哪一個資源對應（檔名第一段）、哪個語言（null = 所有語言共用）。
    /// 檔名有別的限定詞而沒有語言的（<c>Resources.contrast-high.resw</c>）不是預設那一份：null，不讀。
    /// </summary>
    internal static (string Map, string? Culture)? ReswIdentity(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        var dot = stem.IndexOf('.');
        if (dot > 0)
        {
            foreach (var qualifier in stem[(dot + 1)..].Split('_'))
                if (LanguageQualifier(qualifier) is { } tag) return (stem[..dot], tag);
            return null;
        }
        var folder = Path.GetFileName(Path.GetDirectoryName(file) ?? "");
        return (stem, LanguageQualifier(folder) ?? Language(folder));
    }

    private static string? LanguageQualifier(string q)
    {
        foreach (var prefix in (ReadOnlySpan<string>)["lang-", "language-"])
            if (q.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return Language(q[prefix.Length..]);
        return null;
    }

    /// <summary>
    /// 形狀像語言標籤（<c>en</c>、<c>en-us</c>、<c>zh-Hant-TW</c>，大小寫不拘）→ 正規化的寫法（語言小寫、文字系統首字大寫、地區大寫）。
    /// ⚠ 不問作業系統的文化資料庫：Linux CI 常開 globalization-invariant 模式（坑 50）。
    /// 認錯的方向是安全的：一份來源語言的表被當成譯文，只是「目前多寬」量不到，跟沒讀一樣。
    /// </summary>
    internal static string? Language(string tag)
    {
        var m = LanguageTag().Match(tag);
        if (!m.Success) return null;
        var parts = new List<string> { m.Groups["lang"].Value.ToLowerInvariant() };
        if (m.Groups["script"].Success) parts.Add(char.ToUpperInvariant(m.Groups["script"].Value[0]) + m.Groups["script"].Value[1..].ToLowerInvariant());
        if (m.Groups["region"].Success) parts.Add(m.Groups["region"].Value.ToUpperInvariant());
        return string.Join('-', parts);
    }

    [GeneratedRegex(@"^(?<lang>[a-z]{2,3})(?:-(?<script>[a-z]{4}))?(?:-(?<region>[a-z]{2}|[0-9]{3}))?$", RegexOptions.IgnoreCase)]
    private static partial Regex LanguageTag();

    // {loc:Uid src/App/App.csproj|Save.Content}（WinUiRewrite 產的；範圍只有 [\w./-]）
    [GeneratedRegex(@"^\{loc:Uid (?<key>[\w./|-]+)\}$")]
    private static partial Regex UidKeyRegex();
}
