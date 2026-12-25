using System.Text.Json;
using System.Text.Json.Serialization;

namespace XamlFit.Core.Fonts;

/// <summary>
/// <c>xamlfit.fonts.json</c> 的讀寫。
///
/// **這個檔案裡只有數字。** 沒有字形外框、沒有字型程式碼、沒有任何可以還原成字型的東西。
/// 使用者在「有字型」的機器上從自己已授權的字型匯出，commit 進自己的 repo；
/// CI 讀數字，不需要安裝任何字型。我們從未散布任何字型。
///
/// ⚠ 發版前仍要確認字型 EULA 對「萃取 advance width 並 commit」的立場（規畫書 §4.2）。
/// </summary>
public sealed class MetricsFile
{
    /// <summary>
    /// 2：印度系文字「文字系統/語言系統」的表只存跟預設語言系統不一樣的項目（<see cref="Removed"/> = 預設有、這個語言系統沒有）。
    /// Nirmala UI 的天城文有六個語言系統，幾乎一模一樣：完整的度量檔少約 1 MB。讀 1 的檔案照舊。
    /// </summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>語言系統的差異表裡「這一項預設有、這個語言系統沒有」。</summary>
    private const int Removed = int.MinValue;

    [JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    [JsonPropertyName("generatedBy")] public string GeneratedBy { get; set; } = "xamlfit";
    [JsonPropertyName("generatedOn")] public string GeneratedOn { get; set; } = "";
    [JsonPropertyName("note")]
    public string Note { get; set; } =
        "Advance widths, kerning adjustments and the widths of shaped letters and clusters only. Contains no glyph outlines and no font software.";
    [JsonPropertyName("fonts")] public List<FontEntry> Fonts { get; set; } = [];

    /// <summary>
    /// 匯出那台機器上裝了哪些家族（掃過的資料夾裡每支字型的家族名，含沒匯出的；只有名字）。
    /// WPF 遇到不是家族名的名字會拆成「家族 + 字面名稱」（Segoe UI Variable → Segoe UI）；要先知道整個名字不是另一支裝著的字型，才能照做。
    /// 舊的度量檔沒有這一欄：不拆。
    /// </summary>
    [JsonPropertyName("installedFamilies")] public List<string>? InstalledFamilies { get; set; }

    public sealed class FontEntry
    {
        [JsonPropertyName("family")] public string Family { get; set; } = "";
        [JsonPropertyName("weight")] public int Weight { get; set; } = 400;
        [JsonPropertyName("style")] public string Style { get; set; } = "Normal";
        [JsonPropertyName("stretch")] public string Stretch { get; set; } = "Normal";
        [JsonPropertyName("legacyFamily")] public string? LegacyFamily { get; set; }
        [JsonPropertyName("variable")] public bool Variable { get; set; }
        [JsonPropertyName("aliases")] public List<string>? Aliases { get; set; }
        [JsonPropertyName("unitsPerEm")] public int UnitsPerEm { get; set; }
        [JsonPropertyName("ascender")] public int Ascender { get; set; }
        [JsonPropertyName("descender")] public int Descender { get; set; }
        [JsonPropertyName("lineGap")] public int LineGap { get; set; }
        [JsonPropertyName("defaultAdvance")] public int DefaultAdvance { get; set; }

        /// <summary>[起始碼位, 結束碼位, 前進寬度] 的陣列。</summary>
        [JsonPropertyName("ranges")] public List<int[]> Ranges { get; set; } = [];

        /// <summary>GPOS 'kern' 的成對調整：lookup 的陣列，每個 lookup 是子表的陣列（見 <see cref="KerningTable"/>）。</summary>
        [JsonPropertyName("kerning")] public List<List<KernEntry>>? Kerning { get; set; }

        /// <summary>字型裡的文字系統與語言系統（「latn」「latn/TRK」）；kernLookupSystems 跟 kerning 一個 lookup 一列，列出掛它的系統。
        /// 沒有這兩個欄位的舊度量檔：每個 lookup 都套。</summary>
        [JsonPropertyName("kernSystems")] public List<string>? KernSystems { get; set; }
        [JsonPropertyName("kernLookupSystems")] public List<List<string>>? KernLookupSystems { get; set; }

        /// <summary>依語言換字形的字：語言系統 → [碼位, 寬度] 的陣列（見 <see cref="FontMetrics.LanguageGlyphs"/>）。</summary>
        [JsonPropertyName("languageGlyphs")] public Dictionary<string, List<int[]>>? LanguageGlyphs { get; set; }

        /// <summary>後面接組合符號時換成比較寬的字形：[碼位, 寬度] 的陣列（見 <see cref="FontMetrics.MarkedWidths"/>）。</summary>
        [JsonPropertyName("markedWidths")] public List<int[]>? MarkedWidths { get; set; }

        /// <summary>阿拉伯字母的寬度，依 OpenType 語言系統："dflt"、"ARA "…。字母與形狀合成一個數：碼位 × 4 + 形狀（0 獨立、1 字首、2 字中、3 字尾）。
        /// forms＝[碼位, 獨立, 字首, 字中, 字尾]；
        /// pairs＝每個前一個字一列 [前一個字, 這個字, 改變量, 這個字, 改變量, …]（只列非零）；
        /// triples＝每組（中間的字, 結尾的字）一列 [中間的字, 結尾的字, 第一個字, 改變量, 第一個字, 改變量, …]（只列非零）；
        /// pairLetters＝算過成對改變量的字母 [起, 迄]；tripleLetters＝算過三字改變量的結尾字母。
        /// formsFrom／pairsFrom／triplesFrom：跟另一個語言系統一模一樣時只寫它的名字（Segoe UI 的 URD 跟預設完全相同）。</summary>
        [JsonPropertyName("arabic")] public Dictionary<string, ArabicEntry>? Arabic { get; set; }

        /// <summary>Display 模式的 hinting 寬度：每個像素大小一列 [ppem, 起, 迄, 差, 起, 迄, 差, …]，
        /// 差 = hdmx 的寬度 − 線性寬度 0.5 進位，只列非零（一列只有 ppem 表示那個大小全部是 0）。</summary>
        [JsonPropertyName("hinted")] public List<int[]>? Hinted { get; set; }

        /// <summary>印度系字素叢集的寬度改變量，依文字系統（"deva"、"taml"）：每個叢集一列 [改變量, 碼位, 碼位, …]，只列非零。</summary>
        [JsonPropertyName("indic")] public Dictionary<string, List<int[]>>? Indic { get; set; }
    }

    public sealed class ArabicEntry
    {
        [JsonPropertyName("forms")] public List<int[]> Forms { get; set; } = [];
        [JsonPropertyName("pairs")] public List<int[]>? Pairs { get; set; }
        [JsonPropertyName("pairLetters")] public List<int[]>? PairLetters { get; set; }
        [JsonPropertyName("triples")] public List<int[]>? Triples { get; set; }
        [JsonPropertyName("tripleLetters")] public List<int>? TripleLetters { get; set; }
        [JsonPropertyName("formsFrom")] public string? FormsFrom { get; set; }
        [JsonPropertyName("pairsFrom")] public string? PairsFrom { get; set; }
        [JsonPropertyName("triplesFrom")] public string? TriplesFrom { get; set; }
    }

    /// <summary>一個字距子表。格式 1 只有 pairs：每個第一個字一列 [碼位, 第二個字, 調整, 第二個字, 調整, …]；格式 2 是類別：
    /// cov＝第一個字的涵蓋範圍 [起, 迄]、first／second＝[起, 迄, 類別]、n1／n2＝類別數、cells＝[格子序號, 調整]（只列非零）。</summary>
    public sealed class KernEntry
    {
        [JsonPropertyName("pairs")] public List<int[]>? Pairs { get; set; }
        [JsonPropertyName("cov")] public List<int[]>? Coverage { get; set; }
        [JsonPropertyName("first")] public List<int[]>? First { get; set; }
        [JsonPropertyName("second")] public List<int[]>? Second { get; set; }
        [JsonPropertyName("n1")] public int? FirstCount { get; set; }
        [JsonPropertyName("n2")] public int? SecondCount { get; set; }
        [JsonPropertyName("cells")] public List<int[]>? Cells { get; set; }
    }

    private static readonly JsonSerializerOptions Compact = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static List<List<KernEntry>>? ToEntries(KerningTable? table) => table?.Lookups.Select(l => l.Subtables.Select(s => s switch
    {
        KerningPairs p => new KernEntry
        {
            Pairs = [.. p.Pairs.GroupBy(kv => (int)(kv.Key >> 32)).OrderBy(g => g.Key)
                .Select(g => new[] { g.Key }.Concat(g.OrderBy(kv => (int)(uint)kv.Key).SelectMany(kv => new[] { (int)(uint)kv.Key, kv.Value })).ToArray())],
        },
        KerningClasses c => new KernEntry
        {
            Coverage = [.. c.Coverage.Select(r => new[] { r.Start, r.End })],
            First = [.. c.First.Select(r => new[] { r.Start, r.End, r.Class })],
            Second = [.. c.Second.Select(r => new[] { r.Start, r.End, r.Class })],
            FirstCount = c.FirstCount,
            SecondCount = c.SecondCount,
            Cells = [.. c.Cells.OrderBy(kv => kv.Key).Select(kv => new[] { kv.Key, kv.Value })],
        },
        _ => throw new NotSupportedException(),
    }).ToList()).ToList();

    private static KerningTable? WithSystems(KerningTable? table, List<string>? systems, List<List<string>>? perLookup)
    {
        if (table is null || systems is null || perLookup is null || perLookup.Count != table.Lookups.Count) return table;
        return new KerningTable
        {
            Systems = systems.ToHashSet(StringComparer.Ordinal),
            Lookups = [.. table.Lookups.Select((l, i) => new KerningLookup { Subtables = l.Subtables, Systems = perLookup[i].ToHashSet(StringComparer.Ordinal) })],
        };
    }

    private static KerningTable? FromEntries(List<List<KernEntry>>? entries)
    {
        if (entries is not { Count: > 0 }) return null;
        var lookups = new List<KerningLookup>();
        foreach (var lookup in entries)
        {
            var subs = new List<KerningSubtable>();
            foreach (var e in lookup)
            {
                if (e.Pairs is { } pairs)
                {
                    var dict = new Dictionary<long, int>(pairs.Count);
                    foreach (var p in pairs)
                        for (var i = 1; i + 1 < p.Length; i += 2) dict.TryAdd(KerningPairs.Key(p[0], p[i]), p[i + 1]);
                    subs.Add(new KerningPairs { Pairs = dict });
                }
                else if (e.Coverage is { } cov && e.FirstCount is { } n1 && e.SecondCount is { } n2)
                {
                    var cells = new Dictionary<int, int>();
                    foreach (var c in e.Cells ?? []) if (c.Length >= 2) cells[c[0]] = c[1];
                    subs.Add(new KerningClasses
                    {
                        Coverage = [.. cov.Where(r => r.Length >= 2).Select(r => (r[0], r[1])).OrderBy(r => r.Item1)],
                        First = [.. (e.First ?? []).Where(r => r.Length >= 3).Select(r => (r[0], r[1], r[2])).OrderBy(r => r.Item1)],
                        Second = [.. (e.Second ?? []).Where(r => r.Length >= 3).Select(r => (r[0], r[1], r[2])).OrderBy(r => r.Item1)],
                        FirstCount = n1,
                        SecondCount = n2,
                        Cells = cells,
                    });
                }
            }
            if (subs.Count > 0) lookups.Add(new KerningLookup { Subtables = subs });
        }
        return lookups.Count > 0 ? new KerningTable { Lookups = lookups } : null;
    }

    // ⚠ 不用 JsonSerializer 的 WriteIndented 輸出。
    //   它會把每個 [start,end,advance] 攤成五行 —— Segoe UI 一支字型就 2.1 MB。
    //   這個檔案要進使用者的 repo，大小是設計條件，不是細節。
    //   手寫序列化：外層保持可讀的縮排，ranges 壓成一行。讀取端仍是標準 JSON。

    // 語言系統的表 → 跟預設的差異
    private static Dictionary<string, int> Diff(IReadOnlyDictionary<string, int> baseTable, IReadOnlyDictionary<string, int> table)
    {
        var diff = table.Where(kv => !baseTable.TryGetValue(kv.Key, out var v) || v != kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        foreach (var key in baseTable.Keys)
            if (!table.ContainsKey(key)) diff[key] = Removed;
        return diff;
    }

    // 連寫改變量的鍵是「+碼位」：存成 [改變量, -碼位]
    // 「+a,b」存成 [改變量, -a, -b]；「+1」（後面接標點）存成 [改變量, -1]
    // 「>碼位,…」（叢集交界）存成 [改變量, 0, 碼位, …]；「>」（只有子音的叢集，緬甸文依符號記）存成 [改變量, 0]
    private static List<int[]> EncodeIndic(IReadOnlyDictionary<string, int> table) =>
        [.. table.OrderBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => c.Key.StartsWith('>') ? new[] { c.Value, 0 }.Concat(c.Key[1..].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture))).ToArray()
                : c.Key.StartsWith(IndicClusters.ConjunctPrefix, StringComparison.Ordinal)
                ? new[] { c.Value }.Concat(c.Key[1..].Split(',').Select(x => -int.Parse(x, System.Globalization.CultureInfo.InvariantCulture))).ToArray()
                : new[] { c.Value }.Concat(c.Key.Split(',').Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture))).ToArray())];

    private static Dictionary<string, int> DecodeIndic(List<int[]> rows) => rows.Where(r => r.Length >= 2)
        .ToDictionary(r => r[1] == 0 ? IndicClusters.BoundaryKey(r.Skip(2))
            : r[1] < 0 ? IndicClusters.ConjunctPrefix + string.Join(",", r.Skip(1).Select(x => -x)) : IndicClusters.Key(r.Skip(1)), r => r[0], StringComparer.Ordinal);

    // schemaVersion 2 起，語言系統的表是跟預設的差異：合回去
    private Dictionary<string, IReadOnlyDictionary<string, int>> DecodeIndic(Dictionary<string, List<int[]>> entries, ExpansionBudget budget)
    {
        var decoded = entries.ToDictionary(kv => kv.Key, kv => DecodeIndic(kv.Value));
        if (SchemaVersion < 2) return decoded.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<string, int>)kv.Value);
        var result = new Dictionary<string, IReadOnlyDictionary<string, int>>();
        foreach (var (key, table) in decoded)
        {
            if (!key.Contains('/') || !decoded.TryGetValue(key[..key.IndexOf('/')], out var baseTable)) { result[key] = table; continue; }
            // 每個語言系統複製一份預設的表：幾個字的鍵（「deva/X1」…）就是整張表的複本，算進展開的總數
            budget.Spend(baseTable.Count + (long)table.Count);
            var merged = new Dictionary<string, int>(baseTable, StringComparer.Ordinal);
            foreach (var (k, v) in table)
                if (v == Removed) merged.Remove(k); else merged[k] = v;
            result[key] = merged;
        }
        return result;
    }

    public static MetricsFile FromMetrics(IEnumerable<FontMetrics> metrics, string toolVersion, DateOnly date)
    {
        var f = new MetricsFile
        {
            GeneratedBy = $"xamlfit {toolVersion}",
            GeneratedOn = date.ToString("yyyy-MM-dd"),
        };

        foreach (var m in metrics.OrderBy(m => m.Family, StringComparer.OrdinalIgnoreCase)
                                 .ThenBy(m => m.Weight).ThenBy(m => m.Style))
        {
            f.Fonts.Add(new FontEntry
            {
                Family = m.Family,
                Weight = m.Weight,
                Style = m.Style.ToString(),
                Stretch = m.Stretch,
                LegacyFamily = m.LegacyFamily,
                Variable = m.Variable,
                Aliases = m.Aliases.Count > 0 ? [.. m.Aliases] : null,
                UnitsPerEm = m.UnitsPerEm,
                Ascender = m.Ascender,
                Descender = m.Descender,
                LineGap = m.LineGap,
                DefaultAdvance = m.DefaultAdvance,
                Ranges = [.. m.Ranges.Select(r => new[] { r.Start, r.End, r.Advance })],
                Kerning = ToEntries(m.Kerning),
                KernSystems = m.Kerning?.Systems is { } ks ? [.. ks.Order(StringComparer.Ordinal)] : null,
                KernLookupSystems = m.Kerning is { } kt && kt.Lookups.All(l => l.Systems is not null)
                    ? [.. kt.Lookups.Select(l => l.Systems!.Order(StringComparer.Ordinal).ToList())] : null,
                MarkedWidths = m.MarkedWidths is { Count: > 0 } mw ? [.. mw.OrderBy(x => x.Key).Select(x => new[] { x.Key, x.Value })] : null,
                LanguageGlyphs = m.LanguageGlyphs is { Count: > 0 } lg
                    ? lg.ToDictionary(kv => kv.Key, kv => kv.Value.OrderBy(x => x.Key).Select(x => new[] { x.Key, x.Value }).ToList()) : null,
                Arabic = ToArabicEntries(m.Arabic),
                Indic = m.Indic is { Count: > 0 } indic
                    ? indic.ToDictionary(kv => kv.Key, kv => EncodeIndic(kv.Key.Contains('/') && indic.TryGetValue(kv.Key[..kv.Key.IndexOf('/')], out var baseTable)
                        ? Diff(baseTable, kv.Value) : kv.Value))
                    : null,
                Hinted = m.Hinted is { Count: > 0 } h
                    ? [.. h.OrderBy(kv => kv.Key).Select(kv =>
                        {
                            var row = new List<int> { kv.Key };
                            foreach (var (cp, d) in kv.Value.OrderBy(x => x.Key))
                            {
                                if (row.Count > 1 && row[^2] == cp - 1 && row[^1] == d) row[^2] = cp;
                                else { row.Add(cp); row.Add(cp); row.Add(d); }
                            }
                            return row.ToArray();
                        })]
                    : null,
            });
        }

        return f;
    }

    public string ToJson()
    {
        var sb = new System.Text.StringBuilder(1 << 20);
        sb.Append("{\n");
        sb.Append($"  \"schemaVersion\": {SchemaVersion},\n");
        sb.Append($"  \"generatedBy\": {Quote(GeneratedBy)},\n");
        sb.Append($"  \"generatedOn\": {Quote(GeneratedOn)},\n");
        sb.Append($"  \"note\": {Quote(Note)},\n");
        if (InstalledFamilies is { Count: > 0 } installed)
            sb.Append($"  \"installedFamilies\": [{string.Join(", ", installed.Select(Quote))}],\n");
        sb.Append("  \"fonts\": [\n");

        for (var i = 0; i < Fonts.Count; i++)
        {
            var f = Fonts[i];
            sb.Append("    {\n");
            sb.Append($"      \"family\": {Quote(f.Family)},\n");
            sb.Append($"      \"weight\": {f.Weight},\n");
            sb.Append($"      \"style\": {Quote(f.Style)},\n");
            sb.Append($"      \"stretch\": {Quote(f.Stretch)},\n");
            if (!string.IsNullOrWhiteSpace(f.LegacyFamily)) sb.Append($"      \"legacyFamily\": {Quote(f.LegacyFamily)},\n");
            if (f.Variable) sb.Append("      \"variable\": true,\n");
            if (f.Aliases is { Count: > 0 }) sb.Append($"      \"aliases\": [{string.Join(", ", f.Aliases.Select(Quote))}],\n");
            sb.Append($"      \"unitsPerEm\": {f.UnitsPerEm},\n");
            sb.Append($"      \"ascender\": {f.Ascender},\n");
            sb.Append($"      \"descender\": {f.Descender},\n");
            sb.Append($"      \"lineGap\": {f.LineGap},\n");
            sb.Append($"      \"defaultAdvance\": {f.DefaultAdvance},\n");
            sb.Append("      \"ranges\": [");
            for (var j = 0; j < f.Ranges.Count; j++)
            {
                var r = f.Ranges[j];
                if (j > 0) sb.Append(',');
                sb.Append('[').Append(r[0]).Append(',').Append(r[1]).Append(',').Append(r[2]).Append(']');
            }
            sb.Append(']');
            if (f.Kerning is { Count: > 0 }) sb.Append(",\n      \"kerning\": ").Append(JsonSerializer.Serialize(f.Kerning, Compact));
            if (f.KernSystems is { Count: > 0 }) sb.Append(",\n      \"kernSystems\": ").Append(JsonSerializer.Serialize(f.KernSystems, Compact));
            if (f.KernLookupSystems is { Count: > 0 }) sb.Append(",\n      \"kernLookupSystems\": ").Append(JsonSerializer.Serialize(f.KernLookupSystems, Compact));
            if (f.LanguageGlyphs is { Count: > 0 }) sb.Append(",\n      \"languageGlyphs\": ").Append(JsonSerializer.Serialize(f.LanguageGlyphs, Compact));
            if (f.MarkedWidths is { Count: > 0 }) sb.Append(",\n      \"markedWidths\": ").Append(JsonSerializer.Serialize(f.MarkedWidths, Compact));
            if (f.Arabic is { Count: > 0 }) sb.Append(",\n      \"arabic\": ").Append(JsonSerializer.Serialize(f.Arabic, Compact));
            if (f.Hinted is { Count: > 0 }) sb.Append(",\n      \"hinted\": ").Append(JsonSerializer.Serialize(f.Hinted, Compact));
            if (f.Indic is { Count: > 0 }) sb.Append(",\n      \"indic\": ").Append(JsonSerializer.Serialize(f.Indic, Compact));
            sb.Append('\n');
            sb.Append(i == Fonts.Count - 1 ? "    }\n" : "    },\n");
        }

        sb.Append("  ]\n}\n");
        return sb.ToString();
    }

    private static string Quote(string s) => JsonSerializer.Serialize(s);

    /// <summary>
    /// 讀度量檔：開頭是 gzip 的標記（1F 8B）就先解壓縮。完整的度量檔（37 個家族加緬甸、藏、蒙古文字型）是 30 MB 的 JSON，gzip 之後約 5 MB ——
    /// <c>fonts export</c> 預設就寫壓縮的 <c>xamlfit.fonts.json.gz</c>。
    /// </summary>
    public static MetricsFile Load(string path) => Parse(ReadText(path));

    /// <summary>
    /// 解壓縮後的上限：256 MiB。
    ///
    /// ⚠ 2026-12-24 稽核之前沒有上限。度量檔在 CI 上常是 pull request 的一部分（SECURITY.md），
    ///   而 gzip 的壓縮比可以到一千倍：一個 5 MB 的 .gz 解開是好幾 GB，<c>ReadToEnd</c> 會把 runner 的記憶體吃光。
    /// ⚠ 數字怎麼來的：目前量過最大的真實度量檔是 37 個家族加緬甸、藏、蒙古文字型那一份，JSON 約 38 MB
    ///   （README「fonts export」那一段；repo 裡附的最大一份 samples/corpus/xamlfit.fonts.json 只有 80 KB）。
    ///   256 MiB 是它的六倍多 —— 再多匯出一倍的家族也遠在線內，而一顆 gzip 炸彈在這裡就停。
    ///   要調大之前先量一份真的比較大的檔，不要憑感覺。
    /// </summary>
    public const long MaxDecompressedBytes = 256L * 1024 * 1024;

    /// <summary>度量檔的文字（gzip 的先解壓縮，最多 <see cref="MaxDecompressedBytes"/>）。</summary>
    public static string ReadText(string path) => ReadText(path, MaxDecompressedBytes);

    internal static string ReadText(string path, long maxDecompressedBytes)
    {
        var bytes = ReadBounded(path, maxDecompressedBytes);
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var gz = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
            using var plain = new MemoryStream();
            var buffer = new byte[81920];
            int n;
            while ((n = gz.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (plain.Length + n > maxDecompressedBytes)
                    throw new InvalidDataException(
                        $"it decompresses to more than {maxDecompressedBytes / (1024 * 1024)} MB, which no metrics file comes near — refusing to read it");
                plain.Write(buffer, 0, n);
            }
            plain.Position = 0;
            using var reader = new StreamReader(plain, System.Text.Encoding.UTF8);
            return reader.ReadToEnd();
        }
        using var text = new StreamReader(new MemoryStream(bytes), System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return text.ReadToEnd();
    }

    /// <summary>
    /// 讀檔本身（壓縮前）也有上限，而且只讀一般的檔。
    /// ⚠ 2026-12-25 稽核 F33：設定檔的 <c>metrics</c> 可以是本機的絕對路徑（刻意的），而設定檔是 PR 的一部分。
    ///   File.ReadAllBytes 對 <c>/dev/stdout</c>（工具自己握著寫端的管線）會一直等到 CI 逾時，對 <c>/dev/zero</c> 會長到 2 GB 才丟例外 ——
    ///   256 MiB 的上限原本只管解壓縮之後。不能 seek 的（管線、終端機）直接拒絕；能 seek 但長度不可信的（/dev/zero 回報 0）靠讀的時候數。
    /// </summary>
    private static byte[] ReadBounded(string path, long max)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
        if (!stream.CanSeek)
            throw new InvalidDataException("it is not a regular file (a pipe or a device) — refusing to read it");
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + n > max)
                throw new InvalidDataException(
                    $"it is larger than {max / (1024 * 1024)} MB, which no metrics file comes near — refusing to read it");
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// installedFamilies 只留解析時用得到的：匯出的家族，加上「以匯出的家族名 + 空白開頭」的已安裝家族
    /// （Segoe UI Historic、Segoe UI Variable Text —— 不記它們，WPF 式的「家族 + 字面名稱」拆法會把它們誤當成 Segoe UI）。
    ///
    /// ⚠ 為什麼可以丟掉其他的：FontResolver.SplitFaceName 只在某個前綴是**匯出的**家族時才拆；一個不以任何匯出家族名開頭的名字，
    ///   記不記它，拆的結果都一樣（都是不拆、找不到那個家族）。度量檔常進公開 repo，原本整份記下匯出那台機器裝了哪些字型。
    /// </summary>
    public static List<string> RelevantInstalledFamilies(IEnumerable<string> installed, IEnumerable<string> exported)
    {
        var families = exported.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var prefixes = families.Select(f => f + " ").ToList();
        return [.. families
            .Concat(installed.Where(name => prefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase))))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// 預設不匯出的家族：授權只限 Microsoft 產品使用的字型。
    /// Microsoft 的 Font redistribution FAQ：Segoe UI Variable「not available for licensing or use outside of Microsoft products」。
    /// 使用者在 <c>--family</c> 明寫才匯出（那是使用者自己的決定）。
    /// </summary>
    public static bool IsRestrictedByDefault(string family) =>
        family.StartsWith("Segoe UI Variable", StringComparison.OrdinalIgnoreCase);

    /// <summary>預設的度量檔名（<c>fonts export</c> 寫壓縮的）與找度量檔時認得的兩個名字。</summary>
    public const string DefaultFileName = "xamlfit.fonts.json.gz";
    public static readonly string[] FileNames = ["xamlfit.fonts.json.gz", "xamlfit.fonts.json"];

    /// <summary>
    /// 在這些資料夾裡找度量檔（依序；同一個資料夾兩個名字都有時用比較新的 —— 舊的 .json 留在 repo 裡、新匯出的是 .gz 時不會拿到舊的）。
    /// 都沒有回 null。
    /// </summary>
    public static string? Find(params string[] folders)
    {
        foreach (var folder in folders)
        {
            var found = FileNames.Select(n => Path.Combine(folder, n)).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>寫度量檔：路徑結尾是 .gz 就壓縮。</summary>
    public static void Save(string path, string json)
    {
        if (!path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) { File.WriteAllText(path, json); return; }
        using var file = File.Create(path);
        using var gz = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.SmallestSize);
        var bytes = new System.Text.UTF8Encoding(false).GetBytes(json);
        gz.Write(bytes);
    }

    /// <summary>
    /// Avalonia 內嵌的 Inter（<c>Avalonia.Fonts.Inter</c> 12.2.2 帶的 Inter 3.019，<c>WithInterFont()</c> 實際用的那幾支），隨套件走。
    /// 由 <c>prototype/AvaloniaOracle --dump-inter</c> 倒出字型檔、再用 <c>xamlfit fonts export</c> 產生 —— 跟使用者自己匯出的檔是同一個格式。
    /// Inter 是 SIL Open Font License 1.1，見 THIRD-PARTY-NOTICES。
    /// ⚠ 設定檔宣告 `avalonia.defaultFontFamily` 時，Avalonia 那一趟用它（`FontResolver.ForAvalonia`；使用者的度量檔已經有 Inter 就用使用者的）。
    /// </summary>
    public static MetricsFile AvaloniaInter()
    {
        using var s = typeof(MetricsFile).Assembly.GetManifestResourceStream("XamlFit.Core.avalonia-inter.fonts.json.gz")
                      ?? throw new InvalidOperationException("embedded avalonia-inter.fonts.json.gz is missing");
        using var gz = new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress);
        using var r = new StreamReader(gz);
        return Parse(r.ReadToEnd());
    }

    public static MetricsFile Parse(string json)
    {
        var f = JsonSerializer.Deserialize<MetricsFile>(json)
                ?? throw new InvalidDataException("metrics file is empty");
        if (f.SchemaVersion > CurrentSchemaVersion)
            throw new InvalidDataException(
                $"metrics file schemaVersion {f.SchemaVersion} is newer than this tool understands ({CurrentSchemaVersion}); upgrade xamlfit");
        return f;
    }

    public IReadOnlyList<FontMetrics> ToMetrics() => ToMetrics(MaxExpandedEntries);

    /// <param name="maxExpandedEntries">展開的總數上限（見 <see cref="MaxExpandedEntries"/>）。測試用小的上限驗證拒讀，不必真的配置幾千萬項。</param>
    internal IReadOnlyList<FontMetrics> ToMetrics(long maxExpandedEntries)
    {
        var list = new List<FontMetrics>(Fonts.Count);
        var budget = new ExpansionBudget(maxExpandedEntries);
        foreach (var e in Fonts)
        {
            if (e.UnitsPerEm <= 0) continue;
            // 字距：量的時候每一對字都要走過掛這個系統的每個子表（見 CompiledKerning），子表數不能沒有上限
            if (e.Kerning is { } kerningEntries && kerningEntries.Sum(l => (long)(l?.Count ?? 0)) > MaxKerningSubtables)
                throw new InvalidDataException(
                    $"a face has more than {MaxKerningSubtables:N0} kerning subtables, which no exported font comes near — refusing to read it");
            var ranges = new List<AdvanceRange>(e.Ranges.Count);
            foreach (var r in e.Ranges)
                if (r.Length >= 3) ranges.Add(new AdvanceRange(r[0], r[1], r[2]));
            ranges.Sort((a, b) => a.Start.CompareTo(b.Start));

            list.Add(new FontMetrics
            {
                Family = e.Family,
                Weight = e.Weight,
                Style = Enum.TryParse<FontStyleKind>(e.Style, true, out var s) ? s : FontStyleKind.Normal,
                Stretch = e.Stretch,
                LegacyFamily = e.LegacyFamily,
                Variable = e.Variable,
                Aliases = e.Aliases ?? [],
                UnitsPerEm = e.UnitsPerEm,
                Ascender = e.Ascender,
                Descender = e.Descender,
                LineGap = e.LineGap,
                DefaultAdvance = e.DefaultAdvance,
                Ranges = ranges,
                Kerning = WithSystems(FromEntries(e.Kerning), e.KernSystems, e.KernLookupSystems),
                MarkedWidths = e.MarkedWidths is { Count: > 0 } mwe ? mwe.Where(x => x.Length >= 2).ToDictionary(x => x[0], x => x[1]) : null,
                LanguageGlyphs = e.LanguageGlyphs is { Count: > 0 } lge
                    ? lge.ToDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<int, int>)kv.Value.Where(x => x.Length >= 2).ToDictionary(x => x[0], x => x[1]))
                    : null,
                Arabic = FromArabicEntries(e.Arabic, budget),
                Indic = e.Indic is { Count: > 0 } indicEntries ? DecodeIndic(indicEntries, budget) : null,
                Hinted = e.Hinted is { Count: > 0 } hinted
                    ? hinted.Where(r => r.Length >= 1).ToDictionary(r => r[0], r =>
                        {
                            var map = new Dictionary<int, int>();
                            for (var i = 1; i + 2 < r.Length; i += 3)
                                for (var cp = r[i]; cp <= r[i + 1] && cp - r[i] < 0x10000; cp++)
                                {
                                    budget.Spend(1);
                                    map[cp] = r[i + 2];
                                }
                            return (IReadOnlyDictionary<int, int>)map;
                        })
                    : null,
            });
        }
        return list;
    }

    /// <summary>
    /// 讀進來時建出來的表項總數上限（整份檔案加起來）：hinting 的 [起, 迄, 差] 每個碼位一項（重疊的也算）、阿拉伯文 pairLetters 的 [起, 迄]
    /// 每個碼位一項、阿拉伯文 forms／pairs／triples 每一項（formsFrom／pairsFrom／triplesFrom 指過去的，每個語言系統各算一次）、
    /// 印度系語言系統合回預設表時複製的每一項。超過就整份拒讀（exit 2「cannot read metrics file」），不是少讀一部分、拿殘缺的表去量。
    ///
    /// ⚠ 2026-12-25 稽核之前沒有上限。<see cref="MaxDecompressedBytes"/> 只限位元組，不限展開：
    ///   hinting 一個 [0,65535,1] 十個位元組就是 65,536 次寫入，256 MB 裡塞得下兩千多萬個 —— 讀度量檔就卡幾個小時（CI 上度量檔可能是 PR 帶來的）；
    ///   ppem 各不相同的話就是幾 GB 的記憶體。
    /// ⚠ 數字怎麼來的：2026-12-25 在 Windows 11 上匯出兩份真的度量檔數過 —— 8 個家族（Segoe UI、Arial、Tahoma、Nirmala UI 與四個中日韓 UI 字型，
    ///   --hinted）22.5 MB 的 JSON 是 48.7 萬項（阿拉伯文佔 32 萬、Nirmala UI 的語言系統複本 12 萬、hinting 只有 4.7 萬：真的差值很稀疏）；
    ///   29 個家族 18.5 MB 是 4.4 萬項。每 MB 不到 2.2 萬項，README 那份最大的 38 MB 約 85 萬項。
    ///   16,777,216 是它的 20 倍左右；碰到上限之前，一份惡意的檔案最多讓讀檔花約 0.4 秒、用到約 530 MB 記憶體（4 KB 的 JSON 量到的；上限 64M 時是 2.2 GB，所以不取更大）。
    ///   要調大之前先數一份真的比較大的檔，不要憑感覺。
    /// </summary>
    public const long MaxExpandedEntries = 16L * 1024 * 1024;

    /// <summary>
    /// 一支字面的字距子表（所有 lookup 加起來）上限。量的時候每一對字最多走過這麼多個子表。超過就整份拒讀（exit 2「cannot read metrics file」）。
    /// ⚠ 2026-12-25 稽核之前沒有上限：兩百萬個 [{"pairs":[]}]（28 MB 的 JSON，gzip 後幾十 KB）讓每一對字走兩百萬次，一段長字串就是幾個小時。
    /// ⚠ 數字怎麼來的：2026-12-25 在 Windows 11 上匯出 29 個家族、99 支字面（Calibri、Cambria、Gabriola、Sitka、Palatino、Segoe UI Variable、
    ///   Times New Roman、Bahnschrift…，連同印度系、緬甸、蒙古文字型），最多的是 Calibri Light：9 個 lookup、56 個子表。
    ///   2,000 是它的 35 倍；子表多到這個程度的字型沒見過。要調大之前先匯出一支真的比較多的字型量過。
    /// </summary>
    public const int MaxKerningSubtables = 2_000;

    /// <summary>ToMetrics 展開的項數（見 <see cref="MaxExpandedEntries"/>）。超過就整份拒讀 —— 不是少讀一部分、拿殘缺的表去量。</summary>
    private sealed class ExpansionBudget(long max)
    {
        private long _spent;

        public void Spend(long entries)
        {
            _spent += entries;
            if (_spent > max)
                throw new InvalidDataException(
                    $"its tables expand to more than {max:N0} entries, which no exported metrics file comes near — refusing to read it");
        }
    }

    private static Dictionary<string, ArabicEntry>? ToArabicEntries(IReadOnlyDictionary<string, ArabicShapes>? arabic)
    {
        if (arabic is not { Count: > 0 }) return null;
        static int L(int cp, int form) => cp * 4 + form;

        var result = new Dictionary<string, ArabicEntry>();
        var written = new List<(string Lang, List<int[]> Forms, List<int[]>? Pairs, List<int[]>? Triples)>();
        foreach (var (lang, shapes) in arabic.OrderBy(kv => kv.Key == "dflt" ? "" : kv.Key, StringComparer.Ordinal))
        {
            List<int[]> forms = [.. shapes.Forms.OrderBy(f => f.Key).Select(f => new[] { f.Key }.Concat(f.Value).ToArray())];
            var pairs = shapes.Pairs.Count == 0 ? null : shapes.Pairs
                .Select(p => (A: L((int)(p.Key >> 32), (int)((p.Key >> 30) & 3)), B: L((int)((p.Key >> 2) & 0xFFFFFFF), (int)(p.Key & 3)), D: p.Value))
                .GroupBy(p => p.A).OrderBy(g => g.Key)
                .Select(g => new[] { g.Key }.Concat(g.OrderBy(p => p.B).SelectMany(p => new[] { p.B, p.D })).ToArray()).ToList();
            var triples = shapes.Triples.Count == 0 ? null : shapes.Triples
                .Select(t => (X: L((int)((t.Key >> 38) & 0xFFFF), (int)((t.Key >> 36) & 3)),
                              Y: L((int)((t.Key >> 20) & 0xFFFF), (int)((t.Key >> 18) & 3)),
                              Z: L((int)((t.Key >> 2) & 0xFFFF), (int)(t.Key & 3)), D: t.Value))
                .GroupBy(t => (t.Y, t.Z)).OrderBy(g => g.Key.Y).ThenBy(g => g.Key.Z)
                .Select(g => new[] { g.Key.Y, g.Key.Z }.Concat(g.OrderBy(t => t.X).SelectMany(t => new[] { t.X, t.D })).ToArray()).ToList();

            static bool Same(List<int[]>? a, List<int[]>? b) =>
                a is null ? b is null : b is not null && a.Count == b.Count && a.Zip(b).All(x => x.First.AsSpan().SequenceEqual(x.Second));

            var entry = new ArabicEntry
            {
                PairLetters = Runs(shapes.PairLetters),
                TripleLetters = shapes.TripleLetters.Count > 0 ? [.. shapes.TripleLetters.Order()] : null,
            };
            var formsTwin = written.FirstOrDefault(w => Same(w.Forms, forms)).Lang;
            if (formsTwin is not null) entry.FormsFrom = formsTwin; else entry.Forms = forms;
            var pairsTwin = pairs is null ? null : written.FirstOrDefault(w => Same(w.Pairs, pairs)).Lang;
            if (pairsTwin is not null) entry.PairsFrom = pairsTwin; else entry.Pairs = pairs;
            var triplesTwin = triples is null ? null : written.FirstOrDefault(w => Same(w.Triples, triples)).Lang;
            if (triplesTwin is not null) entry.TriplesFrom = triplesTwin; else entry.Triples = triples;
            // 只記自己有寫資料的欄位：「跟誰一樣」不會指向另一個「跟誰一樣」
            written.Add((lang, formsTwin is null ? forms : null!, pairsTwin is null ? pairs : null, triplesTwin is null ? triples : null));
            result[lang] = entry;
        }
        return result;
    }

    private static Dictionary<string, ArabicShapes>? FromArabicEntries(Dictionary<string, ArabicEntry>? entries, ExpansionBudget budget)
    {
        if (entries is not { Count: > 0 }) return null;
        // 每個語言系統各建一份（formsFrom／pairsFrom／triplesFrom 指向同一份資料時也是各一份）：每一項都算進展開的總數
        Dictionary<int, int[]> Forms(ArabicEntry e)
        {
            budget.Spend(e.Forms.Count);
            return e.Forms.Where(f => f.Length >= 5).ToDictionary(f => f[0], f => f[1..5]);
        }
        Dictionary<long, int> Pairs(ArabicEntry e)
        {
            var map = new Dictionary<long, int>();
            foreach (var row in e.Pairs ?? [])
            {
                budget.Spend(row.Length / 2);
                for (var i = 1; i + 1 < row.Length; i += 2)
                    map[ArabicShapes.Key(row[0] >> 2, row[0] & 3, row[i] >> 2, row[i] & 3)] = row[i + 1];
            }
            return map;
        }
        Dictionary<long, int> Triples(ArabicEntry e)
        {
            var map = new Dictionary<long, int>();
            foreach (var row in e.Triples ?? [])
            {
                budget.Spend(row.Length / 2);
                for (var i = 2; i + 1 < row.Length; i += 2)
                    map[ArabicShapes.Key3(row[i] >> 2, row[i] & 3, row[0] >> 2, row[0] & 3, row[1] >> 2, row[1] & 3)] = row[i + 1];
            }
            return map;
        }
        // [起, 迄] 每個碼位一項。條件與展開跟以前一模一樣（反過來的範圍照舊由 Enumerable.Range 丟例外 → 讀不了），只是先記帳
        HashSet<int> PairLetters(ArabicEntry e)
        {
            var set = new HashSet<int>();
            foreach (var r in e.PairLetters ?? [])
            {
                if (!(r.Length >= 2 && r[1] - r[0] < 0x10000)) continue;
                var count = r[1] - r[0] + 1;
                if (count > 0) budget.Spend(count);
                set.UnionWith(Enumerable.Range(r[0], count));
            }
            return set;
        }
        // 「跟某個語言系統一樣」只指向自己有寫資料的那一個；找不到就當成沒有（量不到，不猜）
        ArabicEntry? Twin(string? lang) => lang is not null && entries.TryGetValue(lang, out var t) ? t : null;

        return entries.ToDictionary(kv => kv.Key, kv => new ArabicShapes
        {
            Forms = Forms(kv.Value.FormsFrom is { } f ? Twin(f) ?? new ArabicEntry() : kv.Value),
            Pairs = Pairs(kv.Value.PairsFrom is { } p ? Twin(p) ?? new ArabicEntry() : kv.Value),
            Triples = Triples(kv.Value.TriplesFrom is { } t ? Twin(t) ?? new ArabicEntry() : kv.Value),
            PairLetters = PairLetters(kv.Value),
            TripleLetters = (kv.Value.TripleLetters ?? []).ToHashSet(),
        });
    }

    /// <summary>一組碼位 → 連續區段 [起, 迄]。</summary>
    private static List<int[]>? Runs(IReadOnlySet<int> cps)
    {
        if (cps.Count == 0) return null;
        var runs = new List<int[]>();
        foreach (var cp in cps.Order())
        {
            if (runs.Count > 0 && runs[^1][1] == cp - 1) runs[^1][1] = cp;
            else runs.Add([cp, cp]);
        }
        return runs;
    }
}
