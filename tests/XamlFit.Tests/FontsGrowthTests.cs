using System.Diagnostics;
using XamlFit.Core.Fonts;

namespace XamlFit.Tests;

/// <summary>
/// 2026-12-25 稽核：字型這一層會被 PR 帶來的輸入（XAML 的文字、FontFamily、xml:lang，以及 CI 上常跟著 PR 的度量檔）
/// 放大成平方或幾十億次工作的地方。每個都改成線性或加上「遠超過真實檔案」的上限；這裡驗證兩件事：
/// 結果跟以前一模一樣（舊的寫法留在測試裡當對照），大的輸入在幾秒內結束。
/// </summary>
public class FontsGrowthTests
{
    private static string S(params int[] cps) => string.Concat(cps.Select(char.ConvertFromUtf32));

    // ───────────── 蒙古文：往回掃到段頭找母音（F10） ─────────────

    /// <summary>改之前的 <see cref="MongolianJoining.FormsOf"/>，一字不改（只有第 10 位那段是往回掃）。</summary>
    private static int[] OldMongolianForms(IReadOnlyList<int> cps)
    {
        static bool Handles(int cp) => MongolianJoining.IsMongolian(cp) || cp is 0x202F or 0x200D;
        static bool IsLetter(int cp) => MongolianJoining.IsLetter(cp);
        static bool Transparent(int cp) => MongolianJoining.IsVariationSelector(cp) || cp is 0x1885 or 0x1886 or 0x18A9;
        static bool JoinCausing(int cp) => cp is 0x180A or 0x200D;
        static bool Extended(int cp) => IsLetter(cp) && cp is not (>= 0x1820 and <= 0x1842);
        static bool Masculine(int cp) => cp is 0x1820 or 0x1823 or 0x1824;
        static bool Feminine(int cp) => cp is 0x1821 or 0x1825 or 0x1826 or 0x1827;
        static bool Vowel(int cp) => cp is >= 0x1820 and <= 0x1827;
        static int Next(IReadOnlyList<int> cps, int i)
        {
            var k = i + 1;
            while (k < cps.Count && Transparent(cps[k])) k++;
            return k < cps.Count ? k : -1;
        }
        static bool Joins(IReadOnlyList<int> cps, int i, int step)
        {
            var k = i + step;
            while (k >= 0 && k < cps.Count && Transparent(cps[k])) k += step;
            return k >= 0 && k < cps.Count && (IsLetter(cps[k]) || JoinCausing(cps[k]));
        }

        var forms = new int[cps.Count];
        for (var i = 0; i < cps.Count; i++)
        {
            var cp = cps[i];
            if (!IsLetter(cp))
            {
                forms[i] = (i > 0 && IsLetter(cps[i - 1]) ? 1 : 0) | (i + 1 < cps.Count && IsLetter(cps[i + 1]) ? 2 : 0);
                continue;
            }
            bool prev = Joins(cps, i, -1), next = Joins(cps, i, 1);
            var form = prev && next ? ArabicJoining.Medial : prev ? ArabicJoining.Final : next ? ArabicJoining.Initial : ArabicJoining.Isolated;
            if (i + 1 < cps.Count && MongolianJoining.IsVariationSelector(cps[i + 1])) form |= (cps[i + 1] == 0x180F ? 4 : cps[i + 1] - 0x180A) << 5;
            if (i > 0 && cps[i - 1] is 0x180E or 0x202F) form |= 1 << 8;
            if (i + 1 < cps.Count && cps[i + 1] is 0x180E or 0x202F) form |= 1 << 9;
            for (var k = i - 1; k >= 0 && Handles(cps[k]); k--)
                if (Vowel(cps[k])) { form |= 1 << 10; break; }
            var before = i - 1;
            while (before >= 0 && Transparent(cps[before])) before--;
            if (before >= 0 && Vowel(cps[before])) form |= 1 << 11;
            var neighbor = Vowel(cp) ? before : Next(cps, i);
            if (neighbor >= 0 && neighbor < cps.Count && cps[neighbor] is >= 0x1820 and <= 0x1842) form |= (cps[neighbor] - 0x1820 + 1) << 16;
            forms[i] = form;
        }
        for (var start = 0; start < cps.Count;)
        {
            if (!Handles(cps[start])) { start++; continue; }
            var end = start;
            while (end < cps.Count && Handles(cps[end])) end++;
            bool extended = false, masculine = false, feminine = false;
            for (var k = start; k < end; k++)
            {
                extended |= Extended(cps[k]);
                masculine |= Masculine(cps[k]);
                feminine |= Feminine(cps[k]);
            }
            var flags = (extended ? 4 : 0) | (masculine ? 1 << 3 : feminine ? 2 << 3 : 0);
            for (var k = start; k < end; k++)
                if (IsLetter(cps[k])) forms[k] |= flags;
            start = end;
        }
        return forms;
    }

    [Fact]
    public void Mongolian_forms_are_the_same_as_the_old_back_scan_on_random_strings()
    {
        // 母音、子音、擴充字母、FVS、MVS、窄不換行空白、ZWJ、U+180A、附加符號、標點與不是蒙古文的字（會切斷一段）
        int[] alphabet =
        [
            0x1820, 0x1821, 0x1822, 0x1823, 0x1824, 0x1825, 0x1826, 0x1827,   // 母音
            0x1828, 0x182A, 0x182D, 0x182C, 0x1842, 0x1807,                   // 子音、錫伯文音節分隔號
            0x1843, 0x1887, 0x18AA,                                           // 擴充字母
            0x180B, 0x180C, 0x180D, 0x180F, 0x180E, 0x180A, 0x1885, 0x18A9,   // FVS、MVS、連接、附加符號
            0x202F, 0x200D, 0x1802, 0x1810,                                   // 窄不換行空白、ZWJ、標點、數字
            'a', ' ', 0x3001,                                                 // 不是 Handles() 的字
        ];
        var random = new Random(20261225);
        for (var n = 0; n < 50_000; n++)
        {
            var cps = new int[random.Next(0, 24)];
            for (var i = 0; i < cps.Length; i++) cps[i] = alphabet[random.Next(alphabet.Length)];
            Assert.Equal(OldMongolianForms(cps), MongolianJoining.FormsOf(cps));
        }
    }

    [Fact]
    public void A_long_Mongolian_run_without_vowels_is_not_quadratic()
    {
        // ⚠ 舊的寫法每個字母往回掃到段頭：200,000 個 ᠪ 是 2×10¹⁰ 次（2026-12-25 量過：舊的寫法 49 s，新的 0.03 s）
        const int Ba = 0x182A;
        var cps = Enumerable.Repeat(Ba, 200_000).ToArray();
        var watch = Stopwatch.StartNew();
        var forms = MongolianJoining.FormsOf(cps);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        // 中間的字跟短字串中間的字一樣（字中、沒有母音）
        Assert.Equal(MongolianJoining.FormsOf([Ba, Ba, Ba])[1], forms[100_000]);
        Assert.Equal(0, forms[100_000] & (1 << 10));
    }

    // ───────────── FontFamily 拆「家族 + 字面名稱」（F20） ─────────────

    private static FontResolver Installed(params string[] installed) =>
        new([Kit.Mono("Arial"), Kit.Mono("Arial", weight: 700), Kit.Mono("Times New Roman", style: FontStyleKind.Italic), Kit.Mono("Times New Roman")],
            installedFamilies: installed);

    [Theory]
    [InlineData("Arial Foo Bar", "Arial", 400)]                  // 剩下的字都不是字重／樣式：照 XAML 的字重
    [InlineData("Arial Bold", "Arial", 700)]
    [InlineData("Arial  bold ", "Arial", 700)]                   // 多餘空白、大小寫
    [InlineData("Arial Narrowish Bold", null, 0)]                // 混著的：不拆
    [InlineData("Arial Rounded Foo", null, 0)]                   // 最長的前綴「Arial Rounded」是裝著的另一支：不在度量檔 → 不拆
    [InlineData("Times New Roman Italic", "Times New Roman", 400)]
    [InlineData("Times New Foo", null, 0)]                       // 「Times New」不是家族名
    [InlineData("Zq Arial", null, 0)]
    public void Face_name_splitting_takes_the_longest_known_family_prefix(string name, string? family, int weight)
    {
        var lookup = Installed("Arial", "Arial Rounded", "Times New Roman").Resolve(name, 400, FontStyleKind.Normal, "x");
        if (family is null) { Assert.Empty(lookup.Chain); return; }
        Assert.Equal(family, lookup.Chain[0].Family);
        Assert.Equal(weight, lookup.Chain[0].Weight);
    }

    [Fact]
    public void A_font_family_with_a_hundred_thousand_words_resolves_quickly()
    {
        // ⚠ 舊的寫法 k 由大到小逐個把前 k 個字接起來查表：十萬個字是 5×10⁹ 個字的複製（2026-12-25 量過：舊的寫法這兩次 Resolve 共 169 s，新的 0.04 s）
        var fonts = Installed("Arial", "Times New Roman");
        var junk = string.Join(' ', Enumerable.Repeat("zq", 100_000));
        var watch = Stopwatch.StartNew();
        var unknown = fonts.Resolve(junk, 400, FontStyleKind.Normal, "x");
        var arial = fonts.Resolve("Arial " + junk, 400, FontStyleKind.Normal, "x");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        Assert.Equal(FontMissReason.NoSuchFamily, unknown.Miss);
        Assert.Equal("Arial", arial.Chain[0].Family);   // 跟「Arial Zq」一樣：剩下的字不是字重／樣式，照 XAML 的字重
        Assert.Equal(fonts.Resolve("Arial Zq", 400, FontStyleKind.Normal, "x").Chain, arial.Chain);
    }

    // ───────────── xml:lang 每個字切一次（F45） ─────────────

    [Theory]
    [InlineData("ar-SA", "ARA ")]
    [InlineData("AR_eg", "ARA ")]
    [InlineData("fa", "FAR ")]
    [InlineData("ur-PK", "URD ")]
    [InlineData("ara", "dflt")]
    [InlineData("", "dflt")]
    [InlineData(null, "dflt")]
    [InlineData("-ar", "dflt")]
    public void Arabic_language_system_reads_only_the_primary_subtag(string? language, string expected) =>
        Assert.Equal(expected, ArabicShapes.LanguageSystem(language));

    [Theory]
    [InlineData("mr-IN", "MAR")]
    [InlineData("KOK", "KOK")]
    [InlineData("kok_IN", "KOK")]
    [InlineData("kokx", null)]
    [InlineData("en", null)]
    [InlineData(null, null)]
    public void Indic_language_system_reads_only_the_primary_subtag(string? language, string? expected) =>
        Assert.Equal(expected, IndicClusters.LanguageSystem(language));

    [Theory]
    [InlineData("tr-TR", "TRK")]
    [InlineData("CRH", "CRT")]
    [InlineData("sr_Latn", "SRB")]
    [InlineData("ky-KG", "KIR")]
    [InlineData("trk", null)]
    [InlineData("", null)]
    public void OpenType_language_reads_only_the_primary_subtag(string language, string? expected) =>
        Assert.Equal(expected, OpenTypeLanguage.Tag(language));

    [Theory]
    [InlineData("ja-JP", "ja", true)]
    [InlineData("de-CH-1996", "de-CH", true)]
    [InlineData("de-CH-1996", "de", true)]
    [InlineData("de_CH", "DE", true)]
    [InlineData(" ja ", "ja", true)]
    [InlineData("jax", "ja", false)]
    [InlineData("ja", "ja-JP", false)]
    [InlineData("zh-TW", "zh-Hant", true)]
    [InlineData("zh-TW", "zh-TW", true)]
    [InlineData("zh-TW", "zh", true)]
    [InlineData("zh-Hans-SG", "zh-Hans-SG", true)]
    [InlineData("zh-Hans-SG", "zh-Hans", true)]
    [InlineData("zh-x-y", "zh-x", false)]                            // 中文不是逐段去掉：照 Ancestors
    [InlineData("zhx-y", "zhx", true)]
    public void Language_matching_is_the_same_as_comparing_every_ancestor(string element, string map, bool expected)
    {
        Assert.Equal(expected, FontFallback.LanguageMatches(map, element));
        Assert.Equal(FontFallback.Ancestors(element).Any(t => string.Equals(t, map, StringComparison.OrdinalIgnoreCase)), expected);
    }

    [Fact]
    public void A_megabyte_language_tag_does_not_multiply_with_the_text()
    {
        // ⚠ 舊的寫法每個阿拉伯字母、每個印度系叢集都把整個 xml:lang 切開再轉小寫：1 MB 的語言 × 2 萬個字（2026-12-25 量過：舊的寫法 16 s，新的 0.09 s）
        const int Beh = 0x0628, Ka = 0x0915, AaSign = 0x093E;
        var face = new FontMetrics
        {
            Family = "Mixed",
            UnitsPerEm = 1000,
            DefaultAdvance = 500,
            Ranges = [new AdvanceRange(0x20, 0x7E, 500), new AdvanceRange(0x0621, 0x064A, 400), new AdvanceRange(0x0900, 0x097F, 400)],
            Arabic = new Dictionary<string, ArabicShapes>
            {
                ["dflt"] = new() { Forms = new Dictionary<int, int[]> { [Beh] = [400, 300, 300, 350] }, Pairs = new Dictionary<long, int>(), PairLetters = new HashSet<int> { Beh } },
            },
            Indic = new Dictionary<string, IReadOnlyDictionary<string, int>> { ["deva"] = new Dictionary<string, int> { [IndicClusters.Key([Ka, AaSign])] = -50 } },
        };
        var text = string.Concat(Enumerable.Repeat(S(Beh, Beh, Beh, Beh, ' ', Ka, AaSign, ' '), 2_500));
        var hugeLanguage = new string('q', 1_000_000) + "-ar";
        var expected = TextMeasure.Measure(text, [face], 10, language: "qq");
        var watch = Stopwatch.StartNew();
        var measured = TextMeasure.Measure(text, [face], 10, language: hugeLanguage);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        Assert.Equal(expected, measured);
        Assert.True(expected.IsReliable);
    }

    // ───────────── 度量檔展開（F19、F44） ─────────────

    private static string MetricsJson(string extra) =>
        "{\"schemaVersion\":2,\"fonts\":[{\"family\":\"X\",\"unitsPerEm\":1000,\"ranges\":[[32,126,500]]" + extra + "}]}";

    [Fact]
    public void Hinted_ranges_that_expand_past_the_budget_reject_the_metrics_file()
    {
        // 一個 [0,65535,1] 十個位元組、展開 65,536 項：重複到超過上限（舊的寫法照寫不誤，256 MB 裡塞得下兩千多萬個）
        var triples = (int)(MetricsFile.MaxExpandedEntries / 0x10000) + 2;
        var json = MetricsJson(",\"hinted\":[[12" + string.Concat(Enumerable.Repeat(",0,65535,1", triples)) + "]]");
        var file = MetricsFile.Parse(json);
        var watch = Stopwatch.StartNew();
        var e = Assert.Throws<InvalidDataException>(() => file.ToMetrics());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
        Assert.Contains("refusing to read it", e.Message);
    }

    [Fact]
    public void Arabic_pair_letter_ranges_that_expand_past_the_budget_reject_the_metrics_file()
    {
        var rows = (int)(MetricsFile.MaxExpandedEntries / 0x10000) + 2;
        var json = MetricsJson(",\"arabic\":{\"dflt\":{\"forms\":[],\"pairLetters\":[" + string.Join(',', Enumerable.Repeat("[0,65535]", rows)) + "]}}");
        var file = MetricsFile.Parse(json);
        var watch = Stopwatch.StartNew();
        Assert.Throws<InvalidDataException>(() => file.ToMetrics());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Copies_of_the_default_Indic_table_count_towards_the_budget()
    {
        // 預設的表 1,000 項，每個「deva/Xn」幾個位元組就複製一份。
        // 用小的上限（真的上限要配置幾千萬項才碰得到）：100 份是 100,000 項（另加預設表本身不算：它是照字面讀的）
        var baseRows = string.Join(',', Enumerable.Range(0, 1_000).Select(i => $"[1,{0x0915},{0x0900 + i % 128},{i}]"));
        string Json(int copies) => MetricsJson(",\"indic\":{\"deva\":[" + baseRows + "]," + string.Join(',', Enumerable.Range(0, copies).Select(i => $"\"deva/L{i}\":[]")) + "}");
        Assert.Throws<InvalidDataException>(() => MetricsFile.Parse(Json(101)).ToMetrics(100_000));
        var face = MetricsFile.Parse(Json(99)).ToMetrics(100_000).Single();
        Assert.Equal(1_000, face.Indic!["deva/L98"].Count);
    }

    [Fact]
    public void A_full_size_hinted_table_is_well_inside_the_budget()
    {
        // 匯出只收 72 px 以下（每個 ppem 一列），BMP 每個碼位都有差值的字型：72 × 65,536 項 —— 比任何真的字型都多
        var rows = string.Join(',', Enumerable.Range(1, 72).Select(ppem => $"[{ppem},0,65535,1]"));
        var face = MetricsFile.Parse(MetricsJson(",\"hinted\":[" + rows + "]")).ToMetrics().Single();
        Assert.Equal(72, face.Hinted!.Count);
        Assert.Equal(0x10000, face.Hinted[12].Count);
    }

    [Fact]
    public void Reversed_pair_letter_ranges_still_cannot_be_read()
    {
        // 以前就讀不了（Enumerable.Range 丟例外 → 「cannot read metrics file」）；記帳不改變這件事
        var file = MetricsFile.Parse(MetricsJson(",\"arabic\":{\"dflt\":{\"forms\":[],\"pairLetters\":[[10,2]]}}"));
        Assert.ThrowsAny<ArgumentException>(() => file.ToMetrics());
        // [起, 起-1] 是空的，照舊讀得了
        var empty = MetricsFile.Parse(MetricsJson(",\"arabic\":{\"dflt\":{\"forms\":[],\"pairLetters\":[[10,9],[1574,1576]]}}")).ToMetrics().Single();
        Assert.Equal([1574, 1575, 1576], empty.ArabicFor(null)!.PairLetters.Order());
    }

    // ───────────── 字距：每一對字走過每個子表（F48） ─────────────

    [Fact]
    public void Kerning_index_gives_the_same_adjustment_as_walking_every_lookup()
    {
        var random = new Random(48);
        string[] systemNames = ["latn", "latn/TRK", "cyrl", "DFLT", "grek"];
        for (var t = 0; t < 300; t++)
        {
            var lookups = new List<KerningLookup>();
            for (var l = random.Next(0, 6); l > 0; l--)
            {
                var subs = new List<KerningSubtable>();
                for (var s = random.Next(1, 4); s > 0; s--)
                {
                    if (random.Next(2) == 0)
                    {
                        var pairs = new Dictionary<long, int>();
                        for (var p = random.Next(0, 6); p > 0; p--)
                            pairs[KerningPairs.Key('A' + random.Next(4), 'A' + random.Next(4))] = random.Next(3) == 0 ? 0 : random.Next(-50, 50);
                        subs.Add(new KerningPairs { Pairs = pairs });
                    }
                    else
                    {
                        var cells = new Dictionary<int, int>();
                        for (var c = random.Next(0, 4); c > 0; c--) cells[random.Next(4)] = random.Next(3) == 0 ? 0 : random.Next(-50, 50);
                        subs.Add(new KerningClasses
                        {
                            Coverage = random.Next(4) == 0 ? [] : [('A' + random.Next(2), 'A' + 2 + random.Next(2))],
                            First = [('A', 'B', random.Next(2)), ('C', 'D', 1)],
                            Second = [('A', 'A', 1), ('C', 'D', random.Next(2))],
                            FirstCount = random.Next(1, 3),
                            SecondCount = 2,
                            Cells = cells,
                        });
                    }
                }
                IReadOnlySet<string>? systems = random.Next(3) == 0 ? null : systemNames.Where(_ => random.Next(2) == 0).ToHashSet();
                lookups.Add(new KerningLookup { Subtables = subs, Systems = systems });
            }
            var table = new KerningTable { Lookups = lookups, Systems = systemNames.ToHashSet() };
            foreach (var system in systemNames.Append(null).Append(""))
                for (var a = 'A'; a <= 'E'; a++)
                    for (var b = 'A'; b <= 'E'; b++)
                        Assert.Equal(table.AdjustByWalking(a, b, system), table.Adjust(a, b, system));
        }
    }

    [Fact]
    public void Empty_kerning_lookups_do_not_slow_down_every_character_pair()
    {
        // ⚠ 兩百萬個 [{"pairs":[]}] 在度量檔裡只要 28 MB（gzip 後幾十 KB）；以前每對字都要走過每一個。
        //   這裡直接組（不經過度量檔，所以不受子表數上限擋）：20 萬個空的 lookup × 2 萬對字（2026-12-25 量過：舊的寫法 66 s，新的 0.05 s）
        var real = new KerningLookup { Subtables = [new KerningPairs { Pairs = new Dictionary<long, int> { [KerningPairs.Key('A', 'V')] = -100 } }] };
        var empty = new KerningLookup { Subtables = [new KerningPairs { Pairs = new Dictionary<long, int>() }] };
        var padded = new KerningTable { Lookups = [.. Enumerable.Repeat(empty, 200_000), real] };
        var plain = new KerningTable { Lookups = [real] };
        var text = string.Concat(Enumerable.Repeat("AV", 10_000));
        var expected = TextMeasure.Measure(text, [Kit.Mono(kerning: plain)], 10);
        var watch = Stopwatch.StartNew();
        var measured = TextMeasure.Measure(text, [Kit.Mono(kerning: padded)], 10);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
        Assert.Equal(expected, measured);
        Assert.Equal(10_000 * 5 + 10_000 * 5 - 10_000 * 1.0, measured.WidthPx, 6);
    }

    [Fact]
    public void A_metrics_file_with_too_many_kerning_subtables_is_rejected()
    {
        var lookups = string.Join(',', Enumerable.Repeat("[{\"pairs\":[]}]", MetricsFile.MaxKerningSubtables + 1));
        var file = MetricsFile.Parse(MetricsJson(",\"kerning\":[" + lookups + "]"));
        var e = Assert.Throws<InvalidDataException>(() => file.ToMetrics());
        Assert.Contains("kerning subtables", e.Message);
        // 剛好在上限：照讀
        var atLimit = string.Join(',', Enumerable.Repeat("[{\"pairs\":[[65,86,-100]]}]", MetricsFile.MaxKerningSubtables));
        var face = MetricsFile.Parse(MetricsJson(",\"kerning\":[" + atLimit + "]")).ToMetrics().Single();
        Assert.Equal(-100 * MetricsFile.MaxKerningSubtables, face.Kerning!.Adjust('A', 'V'));
    }
}
