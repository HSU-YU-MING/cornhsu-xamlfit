using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;

namespace XamlFit.Core.Xaml;

/// <summary>文字從哪裡來。只有前兩種是翻譯對象。</summary>
public enum TextSource
{
    /// <summary>XAML 裡寫死的字串。</summary>
    Literal,
    /// <summary>指向資源字串（{x:Static p:Resources.K}、本地化標記延伸…）。</summary>
    Resource,
    /// <summary>綁到資料。不是翻譯對象，但仍可能溢出。</summary>
    DataBound,
}

/// <summary>換行與裁切的組合決定「塞不下」會長什麼樣（規畫書 §4.5 的判定矩陣）。</summary>
public enum WrapMode { NoWrap, Wrap, WrapWithOverflow }

public enum TrimMode { None, CharacterEllipsis, WordEllipsis }

/// <summary>一個會顯示文字的位置。</summary>
public sealed class TextSite
{
    public required string File { get; init; }
    public required int Line { get; init; }
    public required string Element { get; init; }

    public required TextSource Source { get; init; }

    /// <summary>字面文字，或資源鍵的原始寫法。</summary>
    public required string Text { get; init; }

    /// <summary>Source 是 Resource 時，抽出來的資源鍵（抽不出來是 null）。</summary>
    public string? ResourceKey { get; init; }

    /// <summary>來源語言的實際文字：字面字串就是它自己；資源字串是掃描時就查得到的值
    /// （XAML 字串字典）。查不到是 null —— .resx 的值要等 check 模式才讀。</summary>
    public string? SourceText { get; init; }

    public string? FontFamily { get; init; }
    public double FontSize { get; init; }
    public int FontWeight { get; init; } = 400;
    public FontStyleKind FontStyle { get; init; } = FontStyleKind.Normal;

    /// <summary>元素的 Language（xml:lang）。決定 WPF 拿哪支字型補中日韓的字。</summary>
    public string Language { get; init; } = FontFallback.DefaultLanguage;

    public WrapMode Wrap { get; init; } = WrapMode.NoWrap;

    /// <summary>佈景把字串內容畫成大寫／小寫（MahApps 的 Button）。量譯文之前先轉。</summary>
    public Layout.TextCasing Casing { get; init; } = Layout.TextCasing.AsIs;

    /// <summary>TextFormattingMode="Display" 時要檢查的顯示縮放比例；null = 一般（Ideal）模式。</summary>
    public IReadOnlyList<double>? DisplayScales { get; init; }
    public TrimMode Trim { get; init; } = TrimMode.None;

    /// <summary>宣告的高度（垂直裁切判定要用）。</summary>
    public double? Height { get; init; }

    /// <summary>
    /// 可用高度是誰給的，以及路上遇到了什麼（<see cref="Height"/> 是它的 <c>Px</c>）。
    ///
    /// ⚠ 報告一定要印出來源：上界來自祖先的時候，使用者去那個元素上找 <c>Height</c> 會找不到，
    ///   然後以為工具算錯了。1.x 之前這條規則只看得到元素自己宣告的那一種。
    /// </summary>
    public Layout.HeightBound? HeightBound { get; init; }

    public required AvailableWidth Width { get; set; }

    /// <summary>換一個寬度的複本（check 拿 <see cref="AvailableWidth.UpperBoundPx"/> 當上界判溢出時用）。</summary>
    internal TextSite WithWidth(AvailableWidth width)
    {
        var copy = (TextSite)MemberwiseClone();
        copy.Width = width;
        return copy;
    }

    /// <summary>被 ignore 註解壓掉的理由。
    /// ⚠ **理由必填**：沒寫理由的 ignore 是無效的（<see cref="InvalidIgnore"/> 會是 true，
    /// 而這一欄維持 null）。沒有理由的壓抑，等於新開一條靜默退化的通道。</summary>
    public string? SuppressedReason { get; set; }

    /// <summary>有 ignore 註解但沒寫理由 —— 不生效，而且要警告。</summary>
    public bool InvalidIgnore { get; init; }

    /// <summary>Windows 自己畫的文字（宣告了 windowTitleBar 時的視窗標題）。WPF 的後備字型表不適用：
    /// Segoe UI 沒有的字，Windows 用它自己的字型連結補 —— 那種字量不到。</summary>
    public bool DrawnBySystem { get; init; }

    /// <summary>哪一個框架的文字："WPF" 或 "Avalonia"（<see cref="ScanOptions.NativeDialect"/>）。</summary>
    public string Platform { get; set; } = "WPF";

    /// <summary>
    /// 量這段字要用的字型解析器與預設字型；null = 分析器自己的（WPF）。Avalonia 的文字有自己的
    /// （內嵌 Inter、不做 WPF 的複合字型後備、寬度進位到像素：<see cref="FontResolver.ForAvalonia"/>），
    /// 預設字型也不跟著 Windows 的語言走。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public FontResolver? Fonts { get; set; }

    /// <inheritdoc cref="Fonts"/>
    public string? DefaultFontFamily { get; set; }

    public string Location => $"{File}:{Line}";

    public override string ToString() => $"<{Element}> \"{Text}\" @ {Location}";
}
