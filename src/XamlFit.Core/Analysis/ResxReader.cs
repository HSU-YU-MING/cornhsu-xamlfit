using System.Xml.Linq;

namespace XamlFit.Core.Analysis;

/// <summary>一個文化的字串表。</summary>
public sealed record CultureStrings(string Culture, IReadOnlyDictionary<string, string> Values, string File)
{
    /// <summary>每個鍵定義在哪個檔案、第幾行（行號 0 = 不知道）。翻譯完整度的 finding 要指得出位置。
    /// null = 這份表沒記（測試直接建的表）。</summary>
    public IReadOnlyDictionary<string, (string File, int Line)>? Origins { get; init; }
}

/// <summary>一份讀不進來的字串表：檔案（.resx 原樣路徑，.resw 掃描根相對）與它的語言（從檔名判的）。</summary>
public sealed record UnreadableStringTable(string File, string Culture);

/// <summary>
/// 讀 .resx。只取 &lt;data name="K"&gt;&lt;value&gt;V&lt;/value&gt;&lt;/data&gt;，不碰二進位資源。
///
/// 文化從檔名判斷：Strings.resx → 中性；Strings.de.resx → de；Strings.zh-Hant.resx → zh-Hant。
/// </summary>
public static class ResxReader
{
    public const string NeutralCulture = "(neutral)";

    /// <param name="unreadable">讀不進來的檔（路徑原樣）加在這裡。⚠ 呼叫端一定要拿它說話：
    /// 2026-12-24 稽核實跑 —— Strings.de.resx 多一行 <c>&lt;!DOCTYPE root&gt;</c> 或一段合併衝突標記，
    /// 整份德文就從檢查裡消失，<c>check</c> 從 exit 1（3 筆 fail）變成 exit 0／PASS，stderr 一個字都沒有。
    /// 譯文讀不進來跟 XAML 讀不進來是同一件事：沒看到不等於沒問題。</param>
    public static IReadOnlyList<CultureStrings> ReadDirectory(string dir, ICollection<UnreadableStringTable>? unreadable = null)
    {
        var result = new List<CultureStrings>();
        if (!Directory.Exists(dir)) return result;

        // ⚠ 排除規則比對的是「相對於 dir 的路徑」，副檔名不分大小寫 ——
        //   理由見 XamlScanner.EnumerateFiltered 的檔頭，兩個 bug 這裡原本也有。
        foreach (var file in Xaml.XamlScanner.EnumerateFiltered(dir, ".resx", []))
        {
            var one = ReadFile(file);
            if (one is not null) result.Add(one);
            else unreadable?.Add(new UnreadableStringTable(file, CultureOf(file)));
        }

        return result;
    }

    public static CultureStrings? ReadFile(string file) => ReadFile(file, culture: null);

    // 純資源入口先依檔名配對家族，不靠作業系統的文化資料庫。
    internal static (string Family, string Culture) ResourceIdentity(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        var dot = stem.LastIndexOf('.');
        if (dot > 0 && LooksLikeCultureTag(stem[(dot + 1)..]))
            return (Path.Combine(Path.GetDirectoryName(file) ?? "", stem[..dot]), stem[(dot + 1)..].Replace('_', '-'));
        return (Path.Combine(Path.GetDirectoryName(file) ?? "", stem), NeutralCulture);
    }

    internal static CultureStrings? ReadFile(string file, string? culture)
    {
        // null = 讀不進來（壞掉的 XML、DTD、合併衝突標記…）。⚠ 呼叫端要把它當成剖析失敗講出來，
        //   不能當成「這個語言沒有字串」靜靜略過（見 ReadDirectory 的 unreadable）。
        XDocument doc;
        try { doc = Xaml.SafeXml.Load(file, lineInfo: true); }
        catch { return null; }
        if (doc.Root is null || (culture is not null && doc.Root.Name != "root")) return null;

        var path = file.Replace('\\', '/');
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var origins = new Dictionary<string, (string File, int Line)>(StringComparer.Ordinal);
        foreach (var data in doc.Root.Elements("data"))
        {
            var name = data.Attribute("name")?.Value;
            if (string.IsNullOrEmpty(name)) continue;

            // ⚠ type/mimetype 有值代表那是二進位或非字串資源，不是翻譯對象
            if (data.Attribute("type") is not null || data.Attribute("mimetype") is not null) continue;

            var value = data.Element("value")?.Value;
            if (value is null) continue;
            values[name] = value;
            origins[name] = (path, ((System.Xml.IXmlLineInfo)data).LineNumber);
        }

        return new CultureStrings(culture ?? CultureOf(file), values, path) { Origins = origins };
    }

    /// <summary>Strings.de-DE.resx → de-DE；Strings.resx → 中性。</summary>
    internal static string CultureOf(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);   // Strings.de-DE
        var dot = name.LastIndexOf('.');
        if (dot < 0) return NeutralCulture;

        var tag = name[(dot + 1)..];

        // ⚠ 不能只檢查「全是字母」—— My.App.Strings.resx 的 "Strings" 會被當成文化標籤。
        //   交給 .NET 判定，而且要 predefinedOnly，否則 ICU 會替任意字串造一個自訂文化。
        try
        {
            System.Globalization.CultureInfo.GetCultureInfo(tag, predefinedOnly: true);
            return tag;
        }
        catch (System.Globalization.CultureNotFoundException)
        {
            return LooksLikeCultureTag(tag) ? tag : NeutralCulture;
        }
    }

    /// <summary>
    /// 形狀像語言代碼（<c>sr-SP</c>、<c>pt_BR</c>、<c>de</c>），即使 .NET 不認得它。
    ///
    /// ⚠ CorpusRender 對照時抓到的：Playnite 的 <c>sr_SP.xaml</c> 用的是已經廢止的「塞爾維亞與蒙特內哥羅」代碼，
    ///   .NET 不認得，於是那份譯文被當成**來源語言**併進去，整個塞爾維亞文默默沒有檢查。
    ///   一份看起來是譯文的檔案寧可當成一個不認得的語言，也不要當成來源語言。
    /// </summary>
    internal static bool LooksLikeCultureTag(string tag) =>
        System.Text.RegularExpressions.Regex.IsMatch(tag, "^[a-z]{2,3}([-_]([A-Z]{2}|[A-Z][a-z]{3}|[0-9]{3}))?([-_]([A-Z]{2}|[0-9]{3}))?$");
}
