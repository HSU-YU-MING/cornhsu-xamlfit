using System.Globalization;
using System.Text;

namespace XamlFit.Core.Fonts;

public enum FontStyleKind { Normal, Italic, Oblique }

/// <summary>一段連續碼位共用同一個前進寬度。CJK 字型絕大多數字符是全形同寬，
/// 用區間存可以把二萬多筆壓成幾十筆 —— 度量檔要進 repo，大小是設計條件。</summary>
public readonly record struct AdvanceRange(int Start, int End, int Advance);

/// <summary>
/// 一支字型（family + weight + style + stretch）的度量。
///
/// **只有數字，沒有字形。** 這是刻意的：使用者從自己已授權的字型匯出這份數字放進
/// 自己的 repo，CI 不需要安裝任何字型，而我們從未散布任何字型檔。
/// </summary>
public sealed class FontMetrics
{
    public required string Family { get; init; }
    public int Weight { get; init; } = 400;
    public FontStyleKind Style { get; init; } = FontStyleKind.Normal;
    public string Stretch { get; init; } = "Normal";

    /// <summary>舊式家族名（name ID 1），跟 <see cref="Family"/> 不同時才有值。
    /// WPF 兩種寫法都認：<c>FontFamily="Segoe UI" FontWeight="SemiBold"</c> 與 <c>FontFamily="Segoe UI Semibold"</c>。</summary>
    public string? LegacyFamily { get; init; }

    /// <summary>家族名的其他語言版本（「微軟正黑體」）。WPF 用哪個名字都找得到這支字型。</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>可變字型（有 fvar 表）。檔案裡只有預設軸位置的前進寬度 ——
    /// 其他字重的寬度在 HVAR／gvar 裡，沒讀，所以只能量這一個字重。</summary>
    public bool Variable { get; init; }

    /// <summary>字型設計單位。一般是 1000（CFF）或 2048（TrueType）。</summary>
    public required int UnitsPerEm { get; init; }

    public int Ascender { get; init; }
    public int Descender { get; init; }
    public int LineGap { get; init; }

    /// <summary>cmap 查不到的碼位用的寬度（.notdef 的寬度）。
    /// ⚠ 查不到代表這支字型**畫不出這個字**，實際會走字型後備 ——
    /// 所以 TryAdvance 會回 false，由呼叫端決定後備，不要默默用這個值。</summary>
    public int DefaultAdvance { get; init; }

    /// <summary>依 Start 排序，不重疊。</summary>
    public required IReadOnlyList<AdvanceRange> Ranges { get; init; }

    /// <summary>GPOS 'kern' 的成對調整；字型沒有、或度量檔是舊版匯出的時候是 null（量出來偏寬，保守）。</summary>
    public KerningTable? Kerning { get; init; }

    /// <summary>阿拉伯字母的寬度，依 OpenType 語言系統（"dflt"、"ARA "、"FAR "、"URD "）；沒有的話用這支字型畫的阿拉伯文量不到。</summary>
    public IReadOnlyDictionary<string, ArabicShapes>? Arabic { get; init; }

    /// <summary>
    /// 字型 hdmx 表裡的 hinting 後寬度（TextFormattingMode="Display" 用的整數像素寬），依像素大小（ppem）。
    /// 存的是跟「線性寬度四捨五入」的差，只列非零。沒有 hdmx、或 ppem 不在表裡 → Display 模式量不到。
    /// </summary>
    public IReadOnlyDictionary<int, IReadOnlyDictionary<int, int>>? Hinted { get; init; }

    /// <summary>
    /// 印度系文字（"deva"、"taml"）每個字素叢集比「各字 advance 相加」寬或窄多少（字型單位，只列非零；鍵是 <see cref="IndicClusters.Key"/>）。
    /// 有這個文字系統的鍵才量得到。
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>? Indic { get; init; }

    /// <summary>
    /// 依語言換成另一個字形的字（OpenType 'locl'；鍵是語言系統「TRK」「ROM」…）：碼位 → 換過的字形寬度。
    /// Arial 的土耳其文把 i 換成另一個字形，「Ti」的字距就沒了（照原本的字距量偏窄 4.5%）。量的時候：寬度取兩個裡寬的，
    /// 跟它相鄰的字距只套會變寬的。
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<int, int>>? LanguageGlyphs { get; init; }

    /// <summary>後面接組合符號時字形會換成比較寬的字（GSUB 'ccmp'）：碼位 → 最寬的那個字形的寬度（Arial 的 ע + ִ）。</summary>
    public IReadOnlyDictionary<int, int>? MarkedWidths { get; init; }

    /// <summary>
    /// WPF 幫這支字面「合成粗體」時，**每個字**的前進寬度多出來的量（字型單位）。0 = 沒有合成。
    ///
    /// 家族裡一個粗體字面都沒有、而元素要粗體的時候，WPF 不會放棄，它把 Regular 加粗畫出來，
    /// 並且把每個字的前進寬度加寬 —— 度量檔裡只有 Regular 的數字，照抄就會**每個字少 0.02 em**。
    ///
    /// ⚠ 這不是理論值，是 2026-12-10 在 WPF 上實量的（<c>docs/校準紀錄.md</c>）：
    ///   <c>Segoe UI Emoji</c>（只有 Regular）在 8～72 DIP 共 11 個字級下，字重 600 比 400 寬
    ///   **剛好 0.02 em**（只有 12 DIP 差 0.003 DIP）；<c>✓✓✓</c> 寬 3 × 0.02 em，所以是**每個字一次**，
    ///   不是每段一次（代理對的 🎉 與帶變異選擇器的 ☀️ 都算一個字）。門檻在要求字重 **550**：
    ///   500 不加寬、550 就加寬。<c>Segoe UI Symbol</c>、<c>Segoe MDL2 Assets</c> 一樣。
    ///
    /// ⚠ 只在 upem 2048 的字面上量過。存成整數單位（0.02 × 2048 = 40.96 → 41）在 16 DIP 差 0.0003 DIP，
    ///   比容差小四個數量級；要再精確就得讓 <see cref="TryAdvance"/> 回小數。
    /// </summary>
    public int SyntheticBoldUnits { get; init; }

    /// <summary>同一個字面，加上 WPF 合成粗體的加寬。<paramref name="units"/> = 0 時回自己。</summary>
    public FontMetrics WithSyntheticBold(int units) => units == 0 ? this : new()
    {
        Family = Family,
        Weight = Weight,
        Style = Style,
        Stretch = Stretch,
        LegacyFamily = LegacyFamily,
        Aliases = Aliases,
        Variable = Variable,
        UnitsPerEm = UnitsPerEm,
        Ascender = Ascender,
        Descender = Descender,
        LineGap = LineGap,
        DefaultAdvance = DefaultAdvance,
        Ranges = Ranges,
        Kerning = Kerning,
        Arabic = Arabic,
        Indic = Indic,
        Hinted = Hinted,
        LanguageGlyphs = LanguageGlyphs,
        MarkedWidths = MarkedWidths,
        SyntheticBoldUnits = units,
    };

    /// <summary>WPF 對這個家族會不會合成粗體：要求的字重到了門檻，而家族裡沒有任何字面到得了。</summary>
    public static int SyntheticBoldFor(IEnumerable<FontMetrics> family, int weight, int unitsPerEm)
    {
        const int BoldThreshold = 550;   // 實量：500 不加寬、550 加寬
        if (weight < BoldThreshold) return 0;
        foreach (var f in family) if (f.Weight >= BoldThreshold) return 0;
        return (int)Math.Round(0.02 * unitsPerEm, MidpointRounding.AwayFromZero);
    }

    /// <summary>同一個字面，換上另一組 hinting 寬度（<c>fonts export --hinted</c> 補上 GDI 算的）。</summary>
    public FontMetrics WithHinted(IReadOnlyDictionary<int, IReadOnlyDictionary<int, int>> hinted) => new()
    {
        Family = Family,
        Weight = Weight,
        Style = Style,
        Stretch = Stretch,
        LegacyFamily = LegacyFamily,
        Aliases = Aliases,
        Variable = Variable,
        UnitsPerEm = UnitsPerEm,
        Ascender = Ascender,
        Descender = Descender,
        LineGap = LineGap,
        DefaultAdvance = DefaultAdvance,
        Ranges = Ranges,
        Kerning = Kerning,
        Arabic = Arabic,
        Indic = Indic,
        Hinted = hinted,
        LanguageGlyphs = LanguageGlyphs,
        MarkedWidths = MarkedWidths,
        SyntheticBoldUnits = SyntheticBoldUnits,
    };

    /// <summary>Display 模式下這個字在 ppem 像素大小時的寬度（整數像素）。這個 ppem 沒有 hinting 資料回 false。</summary>
    public bool TryHintedAdvance(int codepoint, int ppem, out int px)
    {
        px = 0;
        if (Hinted is null || !Hinted.TryGetValue(ppem, out var deltas) || !TryAdvance(codepoint, out var advance)) return false;
        px = TextMeasure.RoundHalfUp((double)advance * ppem / UnitsPerEm) + (deltas.TryGetValue(codepoint, out var d) ? d : 0);
        return true;
    }

    public ArabicShapes? ArabicFor(string? language) => ArabicForSystem(ArabicShapes.LanguageSystem(language));

    /// <summary><see cref="ArabicFor"/>，語言系統已經算好（<see cref="ArabicShapes.LanguageSystem"/>）：量一段文字時每個字母都要查，語言只算一次。</summary>
    internal ArabicShapes? ArabicForSystem(string languageSystem) =>
        Arabic is null ? null
        : Arabic.TryGetValue(languageSystem, out var s) ? s
        : Arabic.TryGetValue("dflt", out var d) ? d : null;

    /// <summary>這支字型畫不畫得出這個碼位；畫得出就給前進寬度（字型單位）。</summary>
    public bool TryAdvance(int codepoint, out int advance)
    {
        var lo = 0;
        var hi = Ranges.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >> 1;
            var r = Ranges[mid];
            if (codepoint < r.Start) hi = mid - 1;
            else if (codepoint > r.End) lo = mid + 1;
            // 合成粗體的加寬加在這裡：所有量測路徑都走 TryAdvance，一個地方改就夠。
            // 字距、印度系叢集差值、合字差值是「差」不是「寬」，它們不走這裡，所以不會被誤加。
            else { advance = r.Advance + SyntheticBoldUnits; return true; }
        }
        advance = DefaultAdvance;
        return false;
    }

    /// <summary>建議行高（字型單位）。垂直裁切判定要用。</summary>
    public int LineHeight => Ascender - Descender + LineGap;

    public string Id => $"{Family}|{Weight}|{Style}|{Stretch}";

    public override string ToString() => $"{Family} {Weight} {Style} ({Ranges.Count} ranges)";
}

/// <summary>量測結果。⚠ 一定要帶「有沒有量不到的字」出去 ——
/// 把量不到的字當成寬度 0，就會報出「裝得下」這種謊報健康的結論。</summary>
public readonly record struct Measurement(
    double WidthPx, int MissingGlyphs, bool ComplexScript, bool UsedAutoFallback = false)
{
    public bool IsReliable => MissingGlyphs == 0 && !ComplexScript && Unsupported is null;

    /// <summary>量不到的其他原因（Display 模式沒有那個像素大小的 hinting 寬度…）。</summary>
    public string? Unsupported { get; init; }

    /// <summary>報告用：量不到的原因。</summary>
    public string UnreliableReason => Unsupported
        ?? (ComplexScript ? "complex script (advance widths do not sum correctly)" : "glyphs not covered by the font metrics");

    /// <summary>第一個量不到的碼位（沒有的話是 -1）。報告要能說出「缺的是哪個字」，
    /// 使用者才知道該去匯出哪支字型。</summary>
    public int FirstMissing { get; init; } = -1;
}

public static class TextMeasure
{
    /// <summary>GDI 的四捨五入（0.5 進位）。</summary>
    public static int RoundHalfUp(double v) => (int)Math.Floor(v + 0.5);

    /// <summary>
    /// <paramref name="displayScales"/> 不是 null 時是 TextFormattingMode="Display"：照 <see cref="MeasureDisplay"/>；否則照一般的量法。
    /// </summary>
    public static Measurement Measure(string text, FontLookup lookup, double fontSizePx, IReadOnlyList<double>? displayScales) =>
        displayScales is null ? Measure(text, lookup, fontSizePx) : WithDigits(text, t => MeasureDisplay(t, lookup, fontSizePx, displayScales), lookup.Language);

    /// <summary>
    /// TextFormattingMode="Display"：每個字對齊整數像素，寬度用字型 hdmx 表裡那個像素大小的 hinting 寬度，
    /// 字距也四捨五入到整數像素（WpfOracle --display 實測：Segoe UI、Arial、Trebuchet MS 每一組都一樣）。
    /// 像素大小 = 字級 × 顯示縮放（0.5 進位），所以每個縮放比例各量一次、取最寬的；
    /// 任何一個縮放比例、任何一個字沒有 hinting 寬度就是量不到 —— hinting 可以讓字寬多出好幾個像素，沒有上限可以估。
    /// </summary>
    public static Measurement MeasureDisplay(string text, FontLookup lookup, double fontSizePx, IReadOnlyList<double> scales)
    {
        if (string.IsNullOrEmpty(text) || lookup.Chain.Count == 0) return new Measurement(0, 0, false);
        double widest = 0;
        var missing = 0;
        var usedFallback = false;
        var firstMissing = -1;

        // 像素大小剛好是 .5（10 px × 125%）：WPF 有時用小的那個、有時用大的（WpfOracle --display：Tahoma 用小的），
        // 字距還可能照沒進位的大小算（Calibri 18 px × 175%：字寬用 31 或 32 px 都差一個像素）：
        // 字寬兩個都量取寬的，字距在兩個整數與原本的大小裡取最寬的
        var pixelSizes = new List<(double Scale, int Ppem, double[] KernSizes)>();
        foreach (var scale in scales)
        {
            var px = fontSizePx * scale;
            if (Math.Abs(px - Math.Floor(px) - 0.5) < 1e-9)
            {
                double[] kernSizes = [Math.Floor(px), Math.Ceiling(px), px];
                pixelSizes.Add((scale, RoundHalfUp(px), kernSizes));
                pixelSizes.Add((scale, (int)Math.Floor(px), kernSizes));
            }
            else pixelSizes.Add((scale, RoundHalfUp(px), [RoundHalfUp(px)]));
        }

        var displayCps = new List<int>(text.Length);
        foreach (var rune in text.EnumerateRunes()) displayCps.Add(rune.Value);
        var runs = ScriptRuns(displayCps);
        var otLanguage = OpenTypeLanguage.Tag(lookup.Language);
        foreach (var (scale, ppem, kernSizes) in pixelSizes)
        {
            var total = 0;
            FontMetrics? prevFace = null;
            var prevCp = -1;
            var prevSwapped = false;
            var index = -1;          // 第幾個字（碼位）
            var offset = 0;          // UTF-16 位置（WPF 每 100 個字一段，字距不跨段）
            var pending = double.NaN;   // 可變字型上一個字還沒進位的寬度（像素）
            missing = 0;
            void Flush()
            {
                if (double.IsNaN(pending)) return;
                total += (int)Math.Floor(pending + 0.5 + 0.015);
                pending = double.NaN;
            }

            foreach (var rune in text.EnumerateRunes())
            {
                var cp = rune.Value;
                index++;
                var chunkStart = offset > 0 && offset % ChunkLength == 0;
                offset += rune.Utf16SequenceLength;
                if (IsDefaultIgnorable(cp)) { Flush(); prevFace = null; continue; }
                if (IsComplexScript(cp) || ArabicJoining.IsArabic(cp))
                    return new Measurement(0, 0, true) { Unsupported = "TextFormattingMode=\"Display\" with a script that needs shaping" };
                // 組合符號：WPF 可能把它跟前一個字組成另一個字形，hinting 寬度不知道
                if (IsCombiningMark(cp))
                    return new Measurement(0, 0, true) { Unsupported = "TextFormattingMode=\"Display\" with combining marks" };

                FontMetrics? face = null;
                foreach (var f in lookup.Chain)
                    if (f.TryAdvance(cp, out _)) { face = f; break; }
                if (face is null && lookup.Fallback?.Invoke(cp) is { } fb && fb.Face.TryAdvance(cp, out _))
                {
                    if (Math.Abs(fb.Scale - 1) > 1e-9)
                        return new Measurement(0, 0, false) { Unsupported = "TextFormattingMode=\"Display\" with a scaled fallback font" };
                    // 合成粗體的加寬只在 Ideal 模式下實量過（見 FontMetrics.SyntheticBoldUnits）。
                    // Display 模式會把每個字對齊像素格，加寬跟進位怎麼互動沒有量過 —— 不要猜一個數字出來。
                    if (fb.Face.SyntheticBoldUnits != 0)
                        return new Measurement(0, 0, false) { Unsupported = "TextFormattingMode=\"Display\" with a synthetically emboldened fallback font" };
                    face = fb.Face;
                    usedFallback = true;
                }
                if (face is null)
                {
                    Flush();
                    missing++;
                    if (firstMissing < 0) firstMissing = cp;
                    prevFace = null;
                    continue;
                }

                var swappedAdvance = 0;
                var swapped = otLanguage is not null && face.LanguageGlyphs is { } languageGlyphs && languageGlyphs.TryGetValue(otLanguage, out var swaps)
                              && swaps.TryGetValue(cp, out swappedAdvance);
                if (swapped && !face.Variable)
                    return new Measurement(0, 0, false) { Unsupported = "TextFormattingMode=\"Display\" with a letter the element's language draws differently" };
                var kerned = ReferenceEquals(face, prevFace) && face.Kerning is { } kern
                             && kern.Adjust(prevCp, cp, kern.SystemFor(OpenTypeScript(runs[index]), otLanguage)) is var units && units != 0 ? units : 0;
                if (swapped || prevSwapped || chunkStart || index > 0 && runs[index - 1] != runs[index]) kerned = Math.Max(kerned, 0);
                prevSwapped = swapped;
                // 可變字型：WPF 的 Display 寬度是每個字的線性寬度四捨五入（不是 GDI 的 hinting 寬度；15 個實例 × 34 個字 × 8～24 px 實測）。
                // 小數點後 .49x 的有時進位（WPF 的前進寬度有小數，度量檔存的是進位後的整數）：多加 0.015 再進位
                Flush();
                if (face.Variable && face.TryAdvance(cp, out var linearAdvance))
                    pending = Math.Max(linearAdvance, swapped ? swappedAdvance : 0) * ppem / (double)face.UnitsPerEm;
                else if (!face.TryHintedAdvance(cp, ppem, out var px))
                    return new Measurement(0, 0, false)
                    {
                        Unsupported = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"TextFormattingMode=\"Display\": {face.Family} has no hinted widths for {ppem} px ({fontSizePx:0.##} px at {scale * 100:0}% display scaling)"),
                    };
                else total += px;
                if (kerned != 0)
                    // 剛好 .5 的字距 WPF 往大的進（Calibri 32 px：-1.5 → -1）：0.5 進位，不會比任何一種進位法窄。
                    // 可變字型的字距 WPF 怎麼進位找不到規則（四捨五入在 2,025 個句子裡窄了 75 個）：往零的方向取整，一個都不窄
                    total += face.Variable
                        ? (int)Math.Ceiling(kerned * ppem / (double)face.UnitsPerEm - 1e-9)
                        : kernSizes.Max(size => RoundHalfUp(kerned * size / face.UnitsPerEm));
                prevFace = face;
                prevCp = cp;
            }
            Flush();
            widest = Math.Max(widest, total / scale);
        }
        return new Measurement(widest, missing, false, usedFallback) { FirstMissing = firstMissing };
    }
    /// <summary>
    /// 量一段文字在指定字級下的寬度（DIP）。
    ///
    /// 公式：Σ advance(碼位) × 字級 ÷ unitsPerEm
    ///
    /// ⚠ 這條線性公式對應 WPF 的 <c>TextFormattingMode="Ideal"</c>（WPF 的預設）。
    ///   <c>Display</c> 模式會把字符對齊像素格，寬度略有不同。
    /// 字距（GPOS 'kern'）與阿拉伯文的形狀、必用連字有算（見 Core）；其他連字沒算。
    /// </summary>
    /// <param name="declaredCount">鏈的前幾支是 XAML 明寫的；其餘是自動後備。
    /// 用到自動後備的量測會標記出來 —— Windows 的字型連結表可能選到別支字型。</param>
    /// <summary>用一次字型解析的結果去量：明寫的字型鏈畫不出來的字，照 WPF 的規則補。</summary>
    public static Measurement Measure(string text, FontLookup lookup, double fontSizePx)
    {
        if (string.IsNullOrEmpty(text) || lookup.Chain.Count == 0) return new Measurement(0, 0, false);
        var m = WithComposed(text, x => WithDigits(x, t => Core(t, lookup.Chain, lookup.Fallback, fontSizePx, int.MaxValue, lookup.Language), lookup.Language));
        return lookup.RoundUpScales is { Count: > 0 } scales && m.IsReliable ? m with { WidthPx = RoundUp(m.WidthPx, scales) } : m;
    }

    /// <summary>
    /// 版面捨入：Avalonia 把期望尺寸往上捨入到裝置像素（LayoutHelper.RoundLayoutSizeUp：ceil(寬 × 縮放) ÷ 縮放）。
    /// AvaloniaOracle 實測：用 Inter 度量算的寬度進位之後，跟 Avalonia 排出來的 28/28 相同（縮放 1）。
    /// 縮放比例不知道，所以每一個都算、取最大的；1e-6 的容差擋掉 33.000000001 這種浮點誤差變成 34。
    /// </summary>
    public static double RoundUp(double widthPx, IReadOnlyList<double> scales)
    {
        double widest = 0;
        foreach (var s in scales) widest = Math.Max(widest, Math.Ceiling(widthPx * s - 1e-6) / s);
        return widest;
    }

    public static Measurement Measure(
        string text, IReadOnlyList<FontMetrics> fallbackChain, double fontSizePx, int declaredCount = int.MaxValue,
        string? language = null)
    {
        if (string.IsNullOrEmpty(text) || fallbackChain.Count == 0)
            return new Measurement(0, 0, false);
        return WithComposed(text, x => WithDigits(x, t => Core(t, fallbackChain, null, fontSizePx, declaredCount, language), language));
    }

    /// <summary>
    /// 字母加組合符號（越南文常見的分解寫法「e + ̂ + ̣」）：WPF 用字型的 ccmp 把有合成字的組回一個字形（Arial 的「T + e + ̂」
    /// 畫成 T + ê，字距是 T–ê 的，不是 T–e 的）。照原樣量時，後面接符號的字跟前一個字的字距只套會變寬的（見 Core），
    /// 再組回 NFC 量一次（組回的字形可能比原本的字寬），取寬的；globalization-invariant 模式不能正規化，只照原樣量。
    /// 原樣量不到（符號不在字型裡：WPF 畫缺字方框）就是量不到。
    /// </summary>
    private static Measurement WithComposed(string text, Func<string, Measurement> measure)
    {
        var plain = measure(text);
        if (!plain.IsReliable || !text.EnumerateRunes().Any(r => IsCombiningMark(r.Value))) return plain;
        string composed;
        try { composed = text.Normalize(NormalizationForm.FormC); }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException) { return plain; }   // 不成對的代理字元；globalization-invariant 模式不能正規化
        if (composed == text) return plain;
        var other = measure(composed);
        return other.IsReliable && other.WidthPx > plain.WidthPx ? other : plain;
    }

    /// <summary>
    /// 通用的組合符號（拉丁、希臘、西里爾字母上加的重音、聲調）。WPF 一律畫寬度 0（Segoe UI 的 U+0323 在 hmtx 寫 682，畫出來是 0）。
    /// 阿拉伯、印度系、泰文…的符號各自處理，不在這裡。
    /// </summary>
    public static bool IsCombiningMark(int cp) =>
        cp is (>= 0x0300 and <= 0x036F) or (>= 0x1AB0 and <= 0x1AFF) or (>= 0x1DC0 and <= 0x1DFF) or (>= 0x20D0 and <= 0x20FF) or (>= 0xFE20 and <= 0xFE2F)
            // 希伯來文的點（不含 05BE、05C0、05C3、05C6 這些標點）
            or (>= 0x0591 and <= 0x05BD) or 0x05BF or 0x05C1 or 0x05C2 or 0x05C4 or 0x05C5 or 0x05C7;

    /// <summary>
    /// 字的文字系統（解析過「共用」的字）：WPF 依文字系統把一行切成好幾段，字距不跨段套。空白、標點、數字跟著前一個有文字系統的字
    /// （開頭的跟著後一個），組合符號跟著前一個字。希臘文後面的「 A」：空白在希臘文那段、A 在拉丁文那段，WPF 不套「空白–A」的字距
    /// （Arial 的「κλειδί API」偏窄 1.3%）。
    /// </summary>
    internal static int[] ScriptRuns(IReadOnlyList<int> cps)
    {
        var ids = new int[cps.Count];
        for (var i = 0; i < cps.Count; i++) ids[i] = ScriptId(cps[i]);
        var last = -1;
        for (var i = 0; i < ids.Length; i++)
        {
            if (ids[i] == -2) ids[i] = i > 0 ? ids[i - 1] : -1;   // 組合符號：跟著前一個字
            if (ids[i] >= 0) last = ids[i]; else ids[i] = last;
        }
        var next = -1;
        for (var i = ids.Length - 1; i >= 0; i--)
            if (ids[i] >= 0) next = ids[i]; else ids[i] = next;
        return ids;
    }

    /// <summary>WPF 每這麼多個字（UTF-16）一段排版：字距不跨段（WpfOracle --glyphs：第 99、199 個字跟後一個字之間不套字距）。</summary>
    private const int ChunkLength = 100;

    // ScriptRuns 的編號 → OpenType 的文字系統；只有共用字的一段當拉丁文（WPF 量 Calibri 的「",」不套阿拉伯文 lookup 的字距）。
    // 其他文字系統回 null：照舊每個 lookup 都套
    private static string? OpenTypeScript(int run) => run switch
    {
        1 or -1 => "latn",
        2 => "grek",
        3 => "cyrl",
        4 => "armn",
        5 => "hebr",
        6 => "arab",
        7 => "thai",
        8 => "geor",
        _ => null,
    };

    // -1 = 共用（空白、標點、數字、符號、修飾字母），-2 = 組合符號，其他 = 文字系統
    private static int ScriptId(int cp)
    {
        var category = CharUnicodeInfo.GetUnicodeCategory(cp);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) return -2;
        if (category is not (UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or UnicodeCategory.OtherLetter)) return -1;
        return cp switch
        {
            <= 0x024F or (>= 0x0250 and <= 0x02AF) or (>= 0x1D00 and <= 0x1DBF) or (>= 0x1E00 and <= 0x1EFF) or (>= 0x2C60 and <= 0x2C7F)
                or (>= 0xA720 and <= 0xA7FF) or (>= 0xAB30 and <= 0xAB6F) or (>= 0xFF21 and <= 0xFF5A) => 1,   // 拉丁
            (>= 0x0370 and <= 0x03FF) or (>= 0x1F00 and <= 0x1FFF) => 2,                                       // 希臘
            (>= 0x0400 and <= 0x052F) or (>= 0x1C80 and <= 0x1C8F) or (>= 0x2DE0 and <= 0x2DFF) or (>= 0xA640 and <= 0xA69F) => 3,   // 西里爾
            >= 0x0530 and <= 0x058F => 4,                                                                                         // 亞美尼亞
            (>= 0x0590 and <= 0x05FF) or (>= 0xFB1D and <= 0xFB4F) => 5,                                                          // 希伯來
            (>= 0x0600 and <= 0x06FF) or (>= 0x0750 and <= 0x077F) or (>= 0x08A0 and <= 0x08FF) or (>= 0xFB50 and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF) => 6,   // 阿拉伯
            >= 0x0E00 and <= 0x0E7F => 7,                                                                                         // 泰文
            (>= 0x10A0 and <= 0x10FF) or (>= 0x2D00 and <= 0x2D2F) or (>= 0x1C90 and <= 0x1CBF) => 8,                             // 喬治亞
            _ => 1000 + (cp >> 7),   // 其他：依 128 字的區塊粗分
        };
    }

    /// <summary>
    /// 0–9 會被 WPF 換成別的數字：
    /// - 阿拉伯文裡：換成阿拉伯—印度數字（WpfOracle --scripts 實測：元素語言是 ar 時連純數字的字串也換；
    ///   前面最近的字母是阿拉伯文的才換，「8x8」只換第一個）。兩種數字寬度不同 —— Segoe UI 的比較窄、Tahoma 的比較寬。
    /// - 元素語言是 <see cref="NativeZero"/> 列的那幾種：不管前後是什麼字都換（緬甸文 Myanmar Text 的 ၀ 比 0 寬 17%）。
    /// 不去猜哪幾個會換：全換、不換各量一次，取寬的。
    /// </summary>
    private static Measurement WithDigits(string text, Func<string, Measurement> measure, string? language)
    {
        var plain = measure(text);
        if (!text.Any(c => c is >= '0' and <= '9')) return plain;
        var zeros = new List<int>();
        if (NativeZero(language) is { } native) zeros.Add(native);
        if (ArabicShapes.LanguageSystem(language) != "dflt" || text.EnumerateRunes().Any(r => ArabicJoining.IsArabic(r.Value)))
            zeros.Add(ArabicShapes.LanguageSystem(language) is "FAR " or "URD " ? 0x06F0 : 0x0660);
        var widest = plain;
        foreach (var zero in zeros.Distinct())
        {
            var swapped = string.Concat(text.Select(c => c is >= '0' and <= '9' ? char.ConvertFromUtf32(zero + c - '0') : c.ToString()));
            var other = measure(swapped);
            // 換過的數字量不到（Display 模式不量需要排版的文字）：整句量不到，不拿沒換的寬度充數
            if (!other.IsReliable) return plain with { ComplexScript = other.ComplexScript || other.Unsupported is null, Unsupported = other.Unsupported };
            if (other.WidthPx > widest.WidthPx) widest = other;
        }
        return widest;
    }

    /// <summary>
    /// 元素語言是這幾種時，WPF 一律把 0–9 畫成這種文字的數字（回傳那種數字的 0）。WpfOracle --glyphs 對 .NET 列為
    /// 「原生數字」的 97 個文化逐一實測，只有這些會換：km、bn、nqo、fa-AF 雖然也列為原生數字，WPF 不換；同一個語言別的地區（ne-NP、ur-PK）也不換。
    /// </summary>
    public static int? NativeZero(string? language)
    {
        var tag = (language ?? "").Replace('_', '-').ToLowerInvariant();
        var parts = tag.Split('-');
        bool Is(string lang, string? sub = null) => parts[0] == lang && (sub is null || parts.Skip(1).Contains(sub));
        if (Is("my")) return 0x1040;
        if (Is("dz")) return 0x0F20;
        if (Is("ne", "in")) return 0x0966;
        if (Is("ks") && !Is("ks", "deva") || Is("lrc") || Is("mzn") || Is("pa", "arab") || Is("ps") || Is("sd") && !Is("sd", "deva")
            || Is("ur", "in") || Is("uz", "arab"))
            return 0x06F0;
        return null;
    }

    /// <summary>
    /// 逐字加 advance。另外三件事：
    /// - **字距**：同一支字型畫的相鄰兩個字，照 GPOS 'kern' 調（WPF 預設開著）。
    /// - **阿拉伯文**：照 Unicode 的連寫規則選獨立／字首／字中／字尾形狀，用那個形狀的寬度，再加相鄰兩個字母的改變量
    ///   （連字、上下文替換；WpfOracle --scripts 實測）。字型沒有阿拉伯字形資料時，那段量不到。
    /// - 其他需要重排字形的文字系統（印度系…）：標成量不到。
    /// </summary>
    private static Measurement Core(
        string text, IReadOnlyList<FontMetrics> chain, Func<int, (FontMetrics Face, double Scale)?>? fallback,
        double fontSizePx, int declaredCount, string? language)
    {
        var cps = new List<int>(text.Length);
        foreach (var rune in text.AsSpan().EnumerateRunes()) cps.Add(rune.Value);
        var forms = cps.Exists(ArabicJoining.IsArabic) ? ArabicJoining.FormsOf(cps) : null;
        var mongolian = cps.Exists(MongolianJoining.IsMongolian) ? MongolianJoining.FormsOf(cps) : null;
        var mongolianPairEnd = -1;   // 上一段合字對的第二個字（已經算進去了）
        // 有右到左文字時，空白、標點這類中性字可能跟旁邊的字分在不同方向的段落裡，WPF 不跨段套字距
        // （Arial 的「L 空白」-76：阿拉伯文句子裡的「URL 」量出來沒套）。這種位置只套會變寬的字距。
        var bidi = cps.Exists(IsRightToLeft);
        var runs = ScriptRuns(cps);
        var offsets = new int[cps.Count];   // UTF-16 位置
        for (int k = 0, o = 0; k < cps.Count; o += cps[k] > 0xFFFF ? 2 : 1, k++) offsets[k] = o;
        var otLanguage = OpenTypeLanguage.Tag(language);
        // ⚠ 語言系統在這裡算一次，不要搬回迴圈裡：2026-12-25 稽核之前每個阿拉伯字母、每個印度系叢集都把整個 xml:lang 切開再轉小寫一次，
        //   幾 MB 的 xml:lang 配幾 MB 的文字就是兩者相乘。兩個都只看 language，在這一次量測裡不變，結果一樣。
        var arabicSystem = ArabicShapes.LanguageSystem(language);
        var indicLanguage = IndicClusters.LanguageSystem(language);
        var prevSwapped = false;           // 前一個字依語言換了字形（字距只套會變寬的）
        var prevIndex = -1;
        var markSinceBase = false;         // 前一個字之後夾過組合符號
        FontMetrics? lastFace = null;      // 最後一個畫出來的字的字型（組合符號要在它裡面）
        FontMetrics? lastArabicFace = null; // 上一個阿拉伯字母的字型

        double totalUnits = 0;
        var missing = 0;
        var complex = false;
        var usedFallback = false;
        var firstMissing = -1;
        var primary = chain[0];

        FontMetrics? prevFace = null;
        var prevCp = -1;
        double prevScale = 1;
        ArabicShapes? prevShapes = null;   // 前一個阿拉伯字母（中間只隔附加符號）
        var prevArabic = -1;
        var prevForm = -1;
        var afterConjunctHead = false;     // 前一個印度系叢集是「子音 + virama」
        var conjunctFirst = -1;            // 這個叢集是兩個子音連寫的後一個：前一個子音（交界改用 ConjunctTrailKey）
        var prev2Arabic = -1;              // 再前一個字母（同一串裡），三字改變量用
        var prev2Form = -1;
        var markBeforePrev = false;        // prev2 與前一個字母之間夾過附加符號
        var markSincePrev = false;         // 前一個字母之後夾過附加符號

        for (var i = 0; i < cps.Count; i++)
        {
            var cp = cps[i];
            if (IndicClusters.Of(cp) is null) { afterConjunctHead = false; conjunctFirst = -1; }
            // 蒙古文：每個字照形狀查匯出時算好的「最寬會多寬」相加（MVS、FVS 也在表裡：MVS 在字中間 WPF 畫 205 單位寬，不是看不見的字）
            if (mongolian is not null && MongolianJoining.Handles(cp) && MongolianWidth(i, mongolian[i]) is { } mongol)
            {
                totalUnits += mongol;
                prevFace = null;
                continue;
            }
            // 夾在蒙古文裡的標點：WPF 跟蒙古文排成同一段、套蒙古文的規則，可能換成比較寬的字形（表裡只記比較寬的）
            if (mongolian is not null && MongolianJoining.IsCommon(cp) && MongolianCommonWidth(cp) is { } common)
            {
                totalUnits += common;
                prevFace = null;
                continue;
            }
            if (IsDefaultIgnorable(cp)) { prevFace = null; prevShapes = null; continue; }   // 先判斷：U+FEFF 落在阿拉伯表現形式的範圍裡
            // 通用的組合符號：寬 0；前一個字的字型裡沒有它，WPF 畫缺字方框（Verdana 的 U+031B：1 em 寬），量不到
            if (IsCombiningMark(cp))
            {
                if (lastFace is null || !lastFace.TryAdvance(cp, out _)) { missing++; if (firstMissing < 0) firstMissing = cp; }
                markSinceBase = true;
                continue;
            }
            var afterMark = markSinceBase;
            markSinceBase = false;
            if (prevShapes is not null && ArabicJoining.TypeOf(cp) != ArabicJoining.Type.Transparent && !(forms is not null && forms[i] >= 0))
                prevShapes = null;

            // 這個字由哪支字型畫
            FontMetrics? face = null;
            double scale = 1;
            var advance = 0;
            for (var k = 0; k < chain.Count; k++)
            {
                if (!chain[k].TryAdvance(cp, out advance)) continue;
                face = chain[k];
                scale = (double)primary.UnitsPerEm / face.UnitsPerEm;
                if (k >= declaredCount) usedFallback = true;
                break;
            }
            if (face is null && fallback?.Invoke(cp) is { } fb && fb.Face.TryAdvance(cp, out advance))
            {
                face = fb.Face;
                scale = fb.Scale * (double)primary.UnitsPerEm / fb.Face.UnitsPerEm;
                usedFallback = true;
            }
            if (face is null)
            {
                if (IsComplexScript(cp) && !IsArabicPlain(cp)) complex = true;   // 有字型也要組字，先講這個
                missing++;
                if (firstMissing < 0) firstMissing = cp;
                prevFace = null;
                lastFace = null;
                continue;
            }
            lastFace = face;

            // 阿拉伯文的附加符號（母音記號、hamza…）：WPF 給它寬度 0，不管字型的 hmtx 寫多少
            // （Tahoma 的 U+0654 在 hmtx 有寬度，WPF 量出來是 0；WpfOracle --scripts 實測）
            if (ArabicJoining.IsArabic(cp) && CharUnicodeInfo.GetUnicodeCategory(cp) == UnicodeCategory.NonSpacingMark)
            {
                prevFace = null;
                markSincePrev = true;
                continue;
            }

            // 阿拉伯字母：用它在上下文裡的形狀；跟前一個字母之間的連字、上下文替換用成對的改變量
            if (forms is not null && forms[i] >= 0)
            {
                prevFace = null;   // 字距是對基本字形的，形狀換過之後不套
                // 跟前一個字母連寫、卻是別支字型畫的（Dubai 沒有 ؿ，後備字型補）：WPF 每支字型各排一段，兩邊接不起來 —— 量不到
                // （照連寫的形狀量偏窄到 41%）
                var joinsPrevious = forms[i] is ArabicJoining.Medial or ArabicJoining.Final;
                if (joinsPrevious && lastArabicFace is not null && !ReferenceEquals(lastArabicFace, face)) complex = true;
                lastArabicFace = face;
                if (face.ArabicForSystem(arabicSystem) is not { } shapes || !shapes.Forms.TryGetValue(cp, out var formAdvances))
                {
                    complex = true;
                    totalUnits += advance * scale;
                    prevShapes = null;
                    continue;
                }
                totalUnits += formAdvances[forms[i]] * scale;
                var chained = ReferenceEquals(shapes, prevShapes);
                if (chained)
                {
                    if (!shapes.PairLetters.Contains(prevArabic) || !shapes.PairLetters.Contains(cp)) complex = true;   // 這一對沒驗證過
                    else if (shapes.Pairs.TryGetValue(ArabicShapes.Key(prevArabic, prevForm, cp, forms[i]), out var pairDelta))
                        totalUnits += pairDelta * scale;

                    if (shapes.TripleLetters.Contains(cp) && prev2Arabic >= 0)
                    {
                        if (markBeforePrev || markSincePrev || !shapes.PairLetters.Contains(prev2Arabic)) complex = true;
                        else if (shapes.Triples.TryGetValue(ArabicShapes.Key3(prev2Arabic, prev2Form, prevArabic, prevForm, cp, forms[i]), out var tripleDelta))
                            totalUnits += tripleDelta * scale;
                    }
                }
                if (chained) { prev2Arabic = prevArabic; prev2Form = prevForm; }
                else { prev2Arabic = -1; prev2Form = -1; }
                markBeforePrev = chained && markSincePrev;
                markSincePrev = false;
                prevShapes = shapes;
                prevArabic = cp;
                prevForm = forms[i];
                continue;
            }

            // 印度系文字：一個字素叢集一次量（匯出時算好的寬度），叢集之間相加
            if (IndicClusters.Of(cp) is { } indic)
            {
                if (indic.Plain.Contains(cp)) { totalUnits += advance * scale; prevFace = null; continue; }
                var length = IndicClusters.Match(cps, i, indic);
                IReadOnlyDictionary<string, int>? clusters = null;
                if (face.Indic is { } indicData
                    && !(indicLanguage is { } indicLang && indicData.TryGetValue(IndicClusters.DataKey(indic, indicLang), out clusters)))
                    indicData.TryGetValue(indic.Tag, out clusters);
                if (length == 0 || clusters is null)
                {
                    complex = true;
                    totalUnits += advance * scale;
                    prevFace = null;
                    continue;
                }
                var units = 0;
                for (var k = i; k < i + length; k++)
                {
                    if (!face.TryAdvance(cps[k], out var a)) { units = -1; break; }   // 叢集裡的字要同一支字型畫
                    units += a;
                }
                if (units < 0) { complex = true; prevFace = null; continue; }
                var cluster = cps.Skip(i).Take(length).ToList();
                if (indic.StackKeyed)
                {
                    // 疊字的鍵（各種母音符號裡最寬的）＋帶鼻化／送氣符號時它們最多讓疊字變寬多少
                    var stack = IndicClusters.Stack(indic, cluster);
                    units += clusters.TryGetValue(IndicClusters.Key(stack), out var stackChange) ? stackChange : 0;
                    if (cluster.Any(indic.Modifiers.Contains) && clusters.TryGetValue(IndicClusters.ModifierKey, out var modifierChange)) units += modifierChange;
                }
                else if (clusters.TryGetValue(IndicClusters.Key(cluster), out var d)) units += d;
                totalUnits += units * scale;
                // 子音 + virama 後面直接接子音：連寫（半形…）變窄的量，取所有接法裡最少的那個
                var head = IndicClusters.ConjunctHead(indic, cluster);
                // 只套在一串連寫的**第一個** virama：三個子音（क्र्श）時中間那個子音不能同時當下加形又當 reph，兩組加起來會窄掉 30%
                var chained = afterConjunctHead;
                afterConjunctHead = head >= 0;
                // 後面那個叢集自己又是「子音 + virama」（三個子音以上的連寫）也不套：後加形、下加形會再改一次（孟加拉文的 ya-phala）
                var nextIsHead = i + length + 1 < cps.Count && cps[i + length + 1] == indic.Virama
                                 && (i + length + 2 >= cps.Count || !indic.Modifiers.Contains(cps[i + length + 2]));
                // 三個以上子音連寫的開頭：各叢集直接相加，加上匯出時量到「整串比相加最多寬多少」
                if (head >= 0 && !chained && nextIsHead && indic.Consonants.Contains(cps[i + length]))
                {
                    // 剛好三個子音：依後兩個子音記（沒有鍵 = 0）；四個以上用總的最大值
                    var third = i + length + 2;
                    var thirdLength = third < cps.Count && indic.Consonants.Contains(cps[third]) ? IndicClusters.Match(cps, third, indic) : 0;
                    // 高棉文兩個 coeng ro：WPF 畫虛線圓圈，量不到
                    if (indic.SingleSubjoined >= 0 && cps[i + length] == indic.SingleSubjoined && thirdLength > 0 && cps[third] == indic.SingleSubjoined) complex = true;
                    if (thirdLength > 0 && cps[third + thirdLength - 1] != indic.Virama)
                    {
                        // 最後一個子音帶的符號（nukta、母音符號、鼻化符號）有自己的值就用它
                        var sign = IndicClusters.SignOf(indic, cps, third);
                        // 第一個子音是 ra：先查另外記的值（只記跟一般的不一樣的），沒有再查一般的
                        var raFirst = indic.Ra >= 0 && cps[i] == indic.Ra && clusters.ContainsKey(IndicClusters.RaChainMarker);
                        // 最後一個子音不帶符號：扣掉 C1 + C2 連寫值記的，加回這個字串的
                        int three;
                        if (!raFirst && sign < 0 && clusters.TryGetValue(IndicClusters.ChainBareKey3(cps[i + length], cps[third]), out var relative))
                            three = relative + IndicClusters.ConjunctBare(clusters, head, cps[i + length]);
                        else if (!(raFirst && sign >= 0 && clusters.TryGetValue(IndicClusters.RaChainKey3(cps[i + length], cps[third], sign), out three))
                            && !(raFirst && clusters.TryGetValue(IndicClusters.RaChainKey3(cps[i + length], cps[third]), out three))
                            && !(sign >= 0 && clusters.TryGetValue(IndicClusters.ChainKey3(cps[i + length], cps[third], sign), out three))
                            && !clusters.TryGetValue(IndicClusters.ChainKey3(cps[i + length], cps[third]), out three)) three = 0;
                        totalUnits += three * scale;
                    }
                    else if (clusters.TryGetValue(IndicClusters.ChainKey, out var chainChange))
                        totalUnits += chainChange * scale;
                }
                if (head >= 0 && !chained && !nextIsHead && i + length < cps.Count && indic.Consonants.Contains(cps[i + length]) && face.TryAdvance(cps[i + length], out _)
                    && (clusters.TryGetValue(IndicClusters.ConjunctKey(head, cps[i + length], IndicClusters.SignOf(indic, cps, i + length)), out var conjunct)
                        || clusters.TryGetValue(IndicClusters.ConjunctKey(head, cps[i + length]), out conjunct)))
                    totalUnits += conjunct * scale;
                // 叢集會影響下一個叢集的文字系統：後面接同一個文字系統的叢集時，加上匯出時量到的最大變寬
                // 「子音 + virama」後面接子音（兩個子音的連寫）：連寫的值已經是整段的寬度差，交界不另外加（泰盧固文 హ్ + ణ：交界 +1576、連寫 −1877，
                // 兩個都加的話 హ్ణ 偏寬 71%）。三個子音以上的連寫照舊加：拿掉的話窮舉偏窄到 2.6%（連寫後面接的字撐開的量，原本靠這個蓋住）
                var trailFirst = conjunctFirst;
                conjunctFirst = head >= 0 && !chained && !nextIsHead && i + length < cps.Count && indic.Consonants.Contains(cps[i + length]) ? head : -1;
                if (indic.Interacting && i + length < cps.Count && IndicClusters.Of(cps[i + length]) == indic && !indic.Plain.Contains(cps[i + length])
                    && !(head >= 0 && !chained && !nextIsHead && indic.Consonants.Contains(cps[i + length])))
                {
                    int Get(string key) => clusters.TryGetValue(key, out var v) ? v : 0;   // 沒有鍵 = 不撐開
                    if (trailFirst >= 0 && !indic.BoundaryByMarks && clusters.ContainsKey(IndicClusters.ConjunctTrailMarker))
                        totalUnits += Get(IndicClusters.ConjunctTrailKey(trailFirst, cps[i])) * scale;
                    else
                        totalUnits += (!indic.BoundaryByMarks ? Get(IndicClusters.BoundaryKey(cluster))
                            // 依符號記；舊的度量檔是依最後兩個字記的
                            : clusters.ContainsKey(IndicClusters.BoundaryMarksMarker) ? Get(IndicClusters.BoundaryKey(indic, cluster))
                            : Get(IndicClusters.BoundaryKey(cluster.TakeLast(2)))) * scale;
                }
                // 後面接的不是同一個文字系统的字（標點、空白…）：字型可能把它們之間撐開，加上匯出時量到的最大值
                if (i + length < cps.Count && (IndicClusters.Of(cps[i + length]) != indic || indic.Plain.Contains(cps[i + length]))
                    && clusters.TryGetValue(IndicClusters.TrailingKey, out var trailing))
                    totalUnits += trailing * scale;
                i += length - 1;
                prevFace = null;
                continue;
            }

            if (IsComplexScript(cp) && !IsArabicPlain(cp)) complex = true;

            // 元素語言把這個字換成另一個字形（Arial 土耳其文的 i）：寬度取兩個裡寬的，前後的字距只套會變寬的
            var swappedAdvance = 0;
            var swapped = otLanguage is not null && face.LanguageGlyphs is { } languageGlyphs && languageGlyphs.TryGetValue(otLanguage, out var swaps)
                          && swaps.TryGetValue(cp, out swappedAdvance);
            if (swapped && swappedAdvance > advance) advance = swappedAdvance;
            // 後面接組合符號：字型可能把這個字換成比較寬的字形
            if (i + 1 < cps.Count && IsCombiningMark(cps[i + 1]) && face.MarkedWidths is { } marked && marked.TryGetValue(cp, out var markedAdvance) && markedAdvance > advance)
                advance = markedAdvance;
            totalUnits += advance * scale;
            if (ReferenceEquals(face, prevFace) && face.Kerning is { } kern && scale == prevScale)
            {
                // 只套這一段文字的文字系統（與元素語言的語言系統）掛的 lookup
                var adjust = kern.Adjust(prevCp, cp, kern.SystemFor(OpenTypeScript(runs[i]), otLanguage));
                if (swapped || prevSwapped) adjust = Math.Max(adjust, 0);
                if (bidi && (!Rune.IsLetterOrDigit(new Rune(prevCp)) || !Rune.IsLetterOrDigit(new Rune(cp)))) adjust = Math.Max(adjust, 0);
                // 跨文字系統（WPF 分段，不套字距）、中間夾組合符號（字型的 lookup 不一定跳過符號）：只套會變寬的
                if (afterMark || prevIndex >= 0 && runs[prevIndex] != runs[i]) adjust = Math.Max(adjust, 0);
                // 後面接組合符號：這個字可能跟符號組成另一個字形（T + e + ̂ 畫成 T + ê），跟前一個字的字距只套會變寬的
                if (i + 1 < cps.Count && IsCombiningMark(cps[i + 1])) adjust = Math.Max(adjust, 0);
                // WPF 每 100 個字（UTF-16）一段排，字距不跨段（「…процедуру.」的 у 剛好是第 99 個字：「у.」沒套字距）
                if (offsets[i] > 0 && offsets[i] % ChunkLength == 0) adjust = Math.Max(adjust, 0);
                totalUnits += adjust * scale;
            }
            prevFace = face;
            prevCp = cp;
            prevIndex = i;
            prevSwapped = swapped;
            prevScale = scale;
        }

        var px = totalUnits * fontSizePx / primary.UnitsPerEm;
        return new Measurement(px, missing, complex, usedFallback) { FirstMissing = firstMissing };

        // 畫這個字的字型有蒙古文表、表裡有這個字這種形狀：寬度（換算成第一支字型的單位）；否則 null（照一般的字處理，蒙古文字母會被當成量不到）
        // 從 at 開始的一段（合字對或一個字）的寬度；at 是上一段合字對的第二個字時回 0。字型沒有表、表裡沒有這一段回 null
        (FontMetrics Face, double Scale)? MongolianFace(int cp)
        {
            for (var k = 0; k < chain.Count; k++)
                if (chain[k].TryAdvance(cp, out _))
                {
                    if (k >= declaredCount) usedFallback = true;
                    return (chain[k], (double)primary.UnitsPerEm / chain[k].UnitsPerEm);
                }
            if (fallback?.Invoke(cp) is { } fb && fb.Face.TryAdvance(cp, out _))
            {
                usedFallback = true;
                return (fb.Face, fb.Scale * (double)primary.UnitsPerEm / fb.Face.UnitsPerEm);
            }
            return null;
        }

        // 畫這個標點的字型的蒙古文表裡，它夾在蒙古文裡的寬度（只有比原本寬的才有）
        double? MongolianCommonWidth(int cp) =>
            MongolianFace(cp) is { } f && f.Face.Indic is { } data && data.TryGetValue(MongolianJoining.DataKey, out var table)
            && table.TryGetValue(MongolianJoining.CommonKey(cp), out var w) ? w * f.Scale : null;

        double? MongolianWidth(int at, int form)
        {
            if (at == mongolianPairEnd) return 0;
            var cp = cps[at];
            if (MongolianFace(cp) is not { } f || f.Face.Indic is not { } data || !data.TryGetValue(MongolianJoining.DataKey, out var table)) return null;
            var pair = at + 1 < cps.Count && MongolianJoining.IsLetter(cp) && MongolianJoining.IsLetter(cps[at + 1])
                       && table.ContainsKey(MongolianJoining.PairKey(cp, cps[at + 1])) && f.Face.TryAdvance(cps[at + 1], out _);
            if (!table.TryGetValue(MongolianJoining.SegmentKey(cps, at, pair ? 2 : 1, mongolian!), out var w)
                && !table.TryGetValue(MongolianJoining.SegmentKey(cps, at, pair ? 2 : 1, mongolian!, coarse: true), out w)) return null;
            if (pair) mongolianPairEnd = at + 1;
            return w * f.Scale;
        }
    }

    /// <summary>
    /// 看不見、不佔寬度的字：變體選擇符（☀️ 後面的 U+FE0F）、零寬空白／連接符、BOM、方向控制字元。
    /// LayoutOracle 實測：WPF 給它們的寬度都是 0。第一版把它們當成「度量檔裡沒有的字」，
    /// 於是任何帶表情符號變體的字串都變成量不到。
    /// </summary>
    public static bool IsDefaultIgnorable(int cp) =>
        cp is 0x00AD or 0x034F or 0x061C or 0xFEFF
           or (>= 0x180B and <= 0x180F)
           or (>= 0x200B and <= 0x200F)
           or (>= 0x202A and <= 0x202E)
           or (>= 0x2060 and <= 0x206F)
           or (>= 0xFE00 and <= 0xFE0F)
           or (>= 0xE0000 and <= 0xE0FFF);

    private static bool IsRightToLeft(int cp) =>
        cp is (>= 0x0590 and <= 0x08FF) or (>= 0xFB1D and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFF);

    /// <summary>阿拉伯文區塊裡不變形的字：阿拉伯—印度數字、波斯數字、阿拉伯逗號／分號／問號／句號、百分號與千分位符號，
    /// 以及不跟左右連寫的字母。
    /// 照 advance 量（WpfOracle --scripts 實測）。</summary>
    private static bool IsArabicPlain(int cp) =>
        cp is (>= 0x0660 and <= 0x066D) or (>= 0x06F0 and <= 0x06F9) or 0x060C or 0x061B or 0x061F or 0x06D4
        || (ArabicJoining.IsArabic(cp) && ArabicJoining.TypeOf(cp) == ArabicJoining.Type.NonJoining
            && CharUnicodeInfo.GetUnicodeCategory(cp) == UnicodeCategory.OtherLetter);   // 不連寫的字母（hamza ء）

    /// <summary>字形會依上下文變形的文字系統 —— 把 advance 加起來完全不對。
    /// 這類一律標成不可量測，不猜（規畫書 §4.3）。
    ///
    /// 希伯來文（U+0590–05FF、表現形式 FB1D–FB4F）、泰文（U+0E00–0E7F）與寮文（U+0E80–0EFF）**不在這裡**：WpfOracle --scripts 拿真實譯文（寮文是依音節結構產生的 3,000 個字）實測，
    /// 把 advance 加起來（含字距）跟 WPF 只差 0.02% 以內（Segoe UI／Arial／Tahoma；Leelawadee UI／Tahoma）。
    /// 高棉文、緬甸文、藏文走 <see cref="IndicClusters"/>，不會到這裡。
    /// 它們不換字形，附加符號的 advance 本來就是 0。</summary>
    public static bool IsComplexScript(int cp) =>
        cp is (>= 0x0600 and <= 0x08FF)   // 阿拉伯文（含補充與擴充）、敘利亞文、它拿文、N'Ko
           or (>= 0x0900 and <= 0x0DFF)   // 天城文～僧伽羅文（印度系）
           or (>= 0x0F00 and <= 0x0FFF)   // 藏文
           or (>= 0x1000 and <= 0x109F)   // 緬甸文
           or (>= 0x1780 and <= 0x17FF)   // 高棉文
           or (>= 0x1800 and <= 0x18AF)   // 蒙古文
           or (>= 0xFB50 and <= 0xFDFF)   // 阿拉伯表現形式 A
           or (>= 0xFE70 and <= 0xFEFF)   // 阿拉伯表現形式 B
                                          // 也要組字、這支工具沒建模（也沒拿 WPF 對照過）的文字系統：量不到，不拿 advance 相加充數
           or (>= 0x1100 and <= 0x11FF) or (>= 0xA960 and <= 0xA97F) or (>= 0xD7B0 and <= 0xD7FF)   // 韓文的組合字母（不是組好的音節）
           or (>= 0x1900 and <= 0x194F)   // 林布文
           or (>= 0x1980 and <= 0x19DF)   // 新傣仂文
           or (>= 0x1A00 and <= 0x1AAF)   // 布吉文、老傣文
           or (>= 0x1B00 and <= 0x1C4F)   // 峇里文、巽他文、巴塔克文、絨巴文
           or (>= 0x1CD0 and <= 0x1CFF)   // 吠陀擴充符號
           or (>= 0xA800 and <= 0xA82F)   // 錫爾赫特文
           or (>= 0xA840 and <= 0xA87F)   // 八思巴文
           or (>= 0xA880 and <= 0xA8FF)   // 索拉什特拉文、天城文擴充
           or (>= 0xA900 and <= 0xA95F)   // 克耶文、勒姜文
           or (>= 0xA980 and <= 0xAADF)   // 爪哇文、緬甸文擴充 B、占文、緬甸文擴充 A、傣越文
           or (>= 0xAAE0 and <= 0xAAFF) or (>= 0xABC0 and <= 0xABFF)   // 曼尼普爾文
           or (>= 0x10A00 and <= 0x10A5F) // 佉盧文
           or (>= 0x10D00 and <= 0x10D3F) // 哈乃斐羅興亞文（連寫）
           or (>= 0x11000 and <= 0x11DAF) // 婆羅米文以後的印度系擴充（凱提、查克馬、夏拉達、格蘭塔、莫迪…）
           or (>= 0x1E900 and <= 0x1E95F);// 阿德拉姆文（連寫）
}
