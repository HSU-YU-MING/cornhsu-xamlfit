using System.Text.Json;

namespace XamlFit.Core.Measured;

/// <summary>一份畫面資料的指紋：哪個 commit、哪個匯出器、每個輸入檔的雜湊、四支工具各是哪一版。
/// 對不上就是不可信（exit 3）—— 沒有它，說不出「這次數字變了是因為工具改了，還是因為被稽核的 App 改了」
/// （憲法第 1 條）。</summary>
public sealed record ScreenFingerprint(string Raw)
{
    /// <summary>逐位元組比。指紋是「整組對得上才算對」，欄位各自比會讓某一欄悄悄漂掉。
    /// 比的是正規化之後的 JSON 文字（鍵排序、空白拿掉），所以排版不同不算不一樣。</summary>
    public bool Matches(ScreenFingerprint other) => string.Equals(Raw, other.Raw, StringComparison.Ordinal);

    internal static ScreenFingerprint From(JsonElement value) => new(Canonical(value));

    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject()
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        _ => value.GetRawText(),
    };
}

/// <summary>畫面資料裡的一個組合：平台、語言、主題、尺寸、情境、控制項狀態、縮放、翻譯模式。</summary>
public sealed record Combination(string Platform, string Language, string Theme, string Scenario,
    string ControlState, string TranslationMode, double Width, double Height, double Scale)
{
    internal static Combination From(JsonElement value) => new(
        value.GetProperty("platform").GetString()!,
        value.GetProperty("language").GetString()!,
        value.GetProperty("theme").GetString()!,
        value.GetProperty("scenario").GetString()!,
        value.GetProperty("controlState").GetString()!,
        value.GetProperty("translationMode").GetString()!,
        value.GetProperty("size").GetProperty("width").GetDouble(),
        value.GetProperty("size").GetProperty("height").GetDouble(),
        value.GetProperty("scale").GetDouble());
}

/// <summary>字型替代之後真正畫出這一段字的家族，與它畫了幾個 UTF-16 字元。</summary>
public sealed record ResolvedFontRun(string Family, int Utf16Length);

/// <summary>換行之後的續行：以哪一種斷行符號接續，以及那一行的字。</summary>
public sealed record TextContinuation(string Break, string Text);

/// <summary>
/// 一個控制項量到的文字。欄位分成三種，**混在一起用就是把觀測跟推算混在一起**：
///
/// <list type="bullet">
/// <item>觀測事實：<see cref="ActualWidth"/>、<see cref="ActualHeight"/>、<see cref="LineCount"/>、
///   <see cref="Clipped"/> —— 匯出端在真的畫面上看到的。</item>
/// <item>重算的原料：<see cref="Text"/>、<see cref="FontFamily"/>、<see cref="FontSize"/>、
///   <see cref="FontWeight"/>、<see cref="ResolvedFontRuns"/> —— 這支工具用自己的度量表重算一次要用的。</item>
/// <item>匯出端自己的計算：<see cref="RequiredWidth"/> —— ⚠ **不可直接採信**。它算錯沒人會發現，
///   所以要跟重算的結果對照（開工指令 §2 第 4 點）。</item>
/// </list>
/// </summary>
public sealed record RecordedText(
    string Text,
    IReadOnlyList<TextContinuation>? Continuation,
    string FontFamily,
    double FontSize,
    int FontWeight,
    IReadOnlyList<ResolvedFontRun> ResolvedFontRuns,
    double RequiredWidth,
    double ActualWidth,
    double ActualHeight,
    int LineCount,
    bool Clipped,

    /// <summary>
    /// 螢幕上這段字真正看得到多高：一路往上取每一層祖先的框交集。**選填**（格式 1.5 加的）——
    /// 匯出端說不出來的時候整格不寫，所以這裡是 <c>null</c>，不是 0。
    ///
    /// ⚠ 這才是 <see cref="ActualWidth"/> 真正的垂直對應物。<see cref="ActualHeight"/> **不是** ——
    /// 那是文字自己排出來多高，<c>lineCount × 行高</c> 恆等於它，兩個相減永遠是 0。
    /// 沒有這一格的時候，換行的字只能記 <see cref="FitGapReason.UnverifiedHeight"/>。
    /// </summary>
    double? AvailableHeight = null)
{
    /// <summary>這一段字總共幾行（含續行）。<see cref="LineCount"/> 是匯出端**排版後**量到的行數，
    /// 跟這個不一定一樣 —— 不一樣正是有換行發生的證據，所以兩個都留著。</summary>
    public int SourceLineCount => 1 + (Continuation?.Count ?? 0);

    /// <summary>字串裡有明寫的斷行，或匯出端排版後看到超過一行。</summary>
    public bool IsMultiLine => SourceLineCount > 1 || LineCount > 1;
}

/// <summary>一個控制項：id，加上量到的文字（可能沒有這一段 —— 那是「這個匯出端不量文字」，不是量了沒量到）。
///
/// ⚠ 這裡**沒有**政策欄位，而且不是這支工具自己忽略的：共用格式用布林綱要 <c>false</c> 把
/// <c>ellipsisAllowed</c> 與 <c>singleLine</c> 宣告成不准出現的屬性，所以帶政策的畫面資料根本過不了
/// <see cref="ScreenSchema.CheckScreen"/>（exit 2）。政策只能來自版控裡的情境清單
/// （<see cref="ScenarioPolicy"/>）—— 格式讓它連寫進去都不行，比靠讀取端自律可靠。</summary>
public sealed record RecordedControl(string Id, RecordedText? Text);

/// <summary>一份讀進來的畫面資料。</summary>
public sealed class ScreenRecording
{
    public required string Path { get; init; }
    public required string RunId { get; init; }
    public required Combination Combination { get; init; }
    public required ScreenFingerprint Fingerprint { get; init; }
    public required IReadOnlyList<RecordedControl> Controls { get; init; }

    /// <summary>讀一份畫面資料。格式、版本或已知欄位不合法一律丟 <see cref="InvalidDataException"/>
    /// （呼叫端轉成 exit 2 —— 那是「輸入檔錯誤」，不是「有違規」）。</summary>
    public static ScreenRecording Read(Stream input, string path)
    {
        using var document = ScreenSchema.Parse(input);
        var screen = document.RootElement;
        ScreenSchema.CheckScreen(screen);
        var controls = screen.GetProperty("controls").EnumerateArray().Select(ReadControl).ToList();
        ScreenSchema.CheckUnique(controls.Select(c => c.Id), "controls.id");
        return new ScreenRecording
        {
            Path = path,
            RunId = screen.GetProperty("runId").GetString()!,
            Combination = Combination.From(screen.GetProperty("combination")),
            Fingerprint = ScreenFingerprint.From(screen.GetProperty("fingerprint")),
            Controls = controls,
        };
    }

    /// <summary>讀一份獨立供應的期望指紋。<b>獨立</b>是重點：跟畫面資料同一條管線產生的指紋
    /// 對得上只證明那條管線自己一致。</summary>
    public static ScreenFingerprint ReadFingerprint(Stream input)
    {
        using var document = ScreenSchema.Parse(input);
        ScreenSchema.CheckFingerprint(document.RootElement);
        return ScreenFingerprint.From(document.RootElement);
    }

    private static RecordedControl ReadControl(JsonElement control)
    {
        var text = control.TryGetProperty("text", out var measured) && measured.ValueKind == JsonValueKind.Object
            ? ReadText(measured)
            : null;

        return new RecordedControl(control.GetProperty("id").GetString()!, text);
    }

    /// <summary>
    /// 格式的 <c>integer</c>（綱要已經驗過是有限的整數值）讀成 <see cref="int"/>。
    /// ⚠ 不能直接 <c>GetInt32</c>：JSON 的 <c>700.0</c>、<c>7e2</c> 都是合法的整數值，綱要照收，而 <c>GetInt32</c>
    /// 對它們丟 <see cref="FormatException"/> —— 那不在讀檔的 catch 裡，整支程式當掉，不是 exit 2。
    /// 超出 <see cref="int"/> 範圍（綱要只給了下限的欄位寫 <c>1e12</c>）是輸入錯誤，不是截斷。
    /// </summary>
    private static int WholeNumber(JsonElement value, string field)
    {
        if (value.TryGetInt32(out var exact)) return exact;
        var number = value.GetDouble();
        if (number >= int.MinValue && number <= int.MaxValue && number == Math.Truncate(number)) return (int)number;
        throw new InvalidDataException($"invalid {field}");
    }

    private static RecordedText ReadText(JsonElement text) => new(
        text.GetProperty("text").GetString()!,
        text.TryGetProperty("continuation", out var lines)
            ? lines.EnumerateArray()
                .Select(line => new TextContinuation(line.GetProperty("break").GetString()!, line.GetProperty("text").GetString()!))
                .ToList()
            : null,
        text.GetProperty("fontFamily").GetString()!,
        text.GetProperty("fontSize").GetDouble(),
        WholeNumber(text.GetProperty("fontWeight"), "fontWeight"),
        text.GetProperty("resolvedFontRuns").EnumerateArray()
            .Select(run => new ResolvedFontRun(run.GetProperty("family").GetString()!, WholeNumber(run.GetProperty("utf16Length"), "utf16Length")))
            .ToList(),
        text.GetProperty("requiredWidth").GetDouble(),
        text.GetProperty("actualWidth").GetDouble(),
        text.GetProperty("actualHeight").GetDouble(),
        WholeNumber(text.GetProperty("lineCount"), "lineCount"),
        text.GetProperty("clipped").GetBoolean(),
        // 選填：匯出端說不出來就整格不寫 → null（不是 0 —— 0 的意思是「一點都看不到」）。
        text.TryGetProperty("availableHeight", out var canSee) ? canSee.GetDouble() : null);
}
