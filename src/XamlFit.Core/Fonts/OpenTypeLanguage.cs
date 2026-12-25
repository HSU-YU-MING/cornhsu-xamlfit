namespace XamlFit.Core.Fonts;

/// <summary>
/// 元素語言（xml:lang）→ OpenType 語言系統的標記（字型裡「latn/TRK」的「TRK」）。只列 Windows 字型裡拉丁、希臘、西里爾文字系統
/// 下有定義的語言（會換字形或字距的那些，見 <see cref="FontMetrics.LanguageGlyphs"/> 與 <see cref="KerningTable.Systems"/>），
/// 加上常見的；不在表裡的語言用文字系統的預設。
/// </summary>
public static class OpenTypeLanguage
{
    private static readonly Dictionary<string, string> Tags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tr"] = "TRK",
        ["az"] = "AZE",
        ["crh"] = "CRT",
        ["kk"] = "KAZ",
        ["tt"] = "TAT",
        ["ba"] = "BSH",
        ["cv"] = "CHU",
        ["ro"] = "ROM",
        ["mo"] = "MOL",
        ["lt"] = "LTH",
        ["lv"] = "LVI",
        ["pl"] = "PLK",
        ["sr"] = "SRB",
        ["bs"] = "BOS",
        ["hr"] = "HRV",
        ["mk"] = "MKD",
        ["bg"] = "BGR",
        ["ru"] = "RUS",
        ["uk"] = "UKR",
        ["be"] = "BEL",
        ["ca"] = "CAT",
        ["nl"] = "NLD",
        ["de"] = "DEU",
        ["fr"] = "FRA",
        ["es"] = "ESP",
        ["it"] = "ITA",
        ["pt"] = "PTG",
        ["sv"] = "SVE",
        ["da"] = "DAN",
        ["nb"] = "NOR",
        ["no"] = "NOR",
        ["nn"] = "NYN",
        ["fi"] = "FIN",
        ["is"] = "ISL",
        ["hu"] = "HUN",
        ["cs"] = "CSY",
        ["sk"] = "SKY",
        ["sl"] = "SLV",
        ["et"] = "ETI",
        ["el"] = "ELL",
        ["ga"] = "IRI",
        ["cy"] = "WEL",
        ["eu"] = "EUQ",
        ["gl"] = "GAL",
        ["sq"] = "SQI",
        ["mt"] = "MTS",
        ["vi"] = "VIT",
        ["ky"] = "KIR",
        ["tg"] = "TAJ",
        ["mn"] = "MNG",
        ["uz"] = "UZB",
        ["tk"] = "TKM",
        ["ky-KG"] = "KIR",
        ["sr-Latn"] = "SRB",
    };

    /// <summary>語言標記（「tr-TR」「sr-Cyrl-RS」）的語言系統；沒有回 null。</summary>
    public static string? Tag(string? language)
    {
        if (string.IsNullOrEmpty(language)) return null;
        var primary = PrimarySubtag(language);
        // 表裡當得了第一段的鍵都不超過 3 個字（「ky-KG」「sr-Latn」本身有 -，第一段永遠對不上）：更長的不用配置字串去查
        return primary.Length <= 3 && Tags.TryGetValue(primary.ToString(), out var tag) ? tag : null;
    }

    /// <summary>
    /// 語言標記的第一段（第一個 - 或 _ 之前），跟 <c>language.Split('-', '_')[0]</c> 一樣，但不切整串、不配置。
    /// ⚠ 2026-12-25 稽核：xml:lang 沒有長度上限，以前每次都把整串切開（幾 MB 的 xml:lang 每量一個字就切一次）。
    ///   呼叫端只拿第一段跟兩三個字的語言碼比：轉小寫不改長度，所以長度不對的可以直接當成對不上。
    /// </summary>
    internal static ReadOnlySpan<char> PrimarySubtag(string? language)
    {
        var s = (language ?? "").AsSpan();
        var end = s.IndexOfAny('-', '_');
        return end < 0 ? s : s[..end];
    }
}
