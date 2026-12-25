using System.Globalization;
using System.Xml.Linq;
using XamlFit.Core.Fonts;

namespace XamlFit.Core.Xaml;

/// <summary>
/// 一個元素生效的字型。<see cref="Unreadable"/> 不是 null 時，其他欄位**不可信**。
///
/// ⚠ 語料實測：`FontFamily` 用資源引用寫的有 292 處，字面只有 147 處。
///   讀不出來就默默換成預設字型去量，等於三分之二的字型家族都量錯 ——
///   所以「讀不出來」要一路帶到位置上，讓它變成 unmeasurable。
/// </summary>
public readonly record struct FontSpec(
    string Family, double Size, int Weight, FontStyleKind Style, string? Unreadable)
{
    /// <summary>元素的 Language（xml:lang，會繼承）。沒寫是 WPF 的預設 en-US —— 跟 Windows 的語言無關。</summary>
    public string Language { get; init; } = FontFallback.DefaultLanguage;

    /// <summary>TextFormattingMode="Display"：字寬對齊整數像素，要用字型的 hinting 寬度量（<see cref="TextMeasure.MeasureDisplay"/>）。</summary>
    public bool Display { get; init; }

    /// <summary>字型屬性會繼承：本地 → 樣式 → 祖先，都沒有才用預設值。</summary>
    /// <param name="drawnBy">字是內容範本裡的 TextBlock 畫的時候，它自己（含 App 層級的隱含樣式）設的字型屬性。
    /// 有設的照它，沒設的照控制項繼承下來的。</param>
    public static FontSpec Read(StyleIndex styles, XElement el, string defaultFamily, double defaultSize,
        string defaultLanguage = FontFallback.DefaultLanguage, IReadOnlyDictionary<string, Resolved>? drawnBy = null)
    {
        string? unreadable = null;

        // ⚠ 欄（DataGridTextColumn…）身上的 FontSize／FontWeight 是給**儲存格**的，不是給標題的。
        //   LayoutOracle --header-font 實測：欄寫 FontSize=20 FontWeight=Light，標題照樣是
        //   標題樣式的 16 SemiBold；沒有標題樣式時是 DataGrid 的字型。
        var headerKey = Layout.WidthResolver.ColumnHeaderKey(el.Name.LocalName);

        string Get(string property, string fallback)
        {
            var r = drawnBy is not null && drawnBy.TryGetValue(property, out var own) && own.Kind != ResolveKind.NotSet ? own
                : headerKey is null ? styles.ResolveEx(el, property, inheritable: true)
                : HeaderFont(property);
            if (r.IsUnreadable) { unreadable ??= $"{property} is not statically readable ({Clip(r.Why, MaxQuotedReason)})"; return fallback; }
            return r.IsValue ? r.Value! : fallback;
        }

        Resolved HeaderFont(string property)
        {
            var fromStyle = styles.ImplicitSetter(el, headerKey!, property);
            if (fromStyle.Kind != ResolveKind.NotSet) return fromStyle;
            return el.Parent is { } parent ? styles.ResolveEx(parent, property, inheritable: true) : Resolved.NotSet;
        }

        var family = Get("FontFamily", defaultFamily);
        var sizeText = Get("FontSize", "");
        var weightText = Get("FontWeight", "");
        var styleText = Get("FontStyle", "");
        var stretch = Get("FontStretch", "");
        var formatting = Get("TextOptions.TextFormattingMode", "");
        var kerning = Get("Typography.Kerning", "");

        var size = defaultSize;
        if (sizeText.Length > 0)
        {
            if (TryFontSize(sizeText, out var s)) size = s;
            else unreadable ??= $"FontSize=\"{Clip(sizeText)}\" is not a size this tool can read";
        }

        // 度量檔裡每個家族只當成正常寬度的字面；壓縮／加寬的字面是另一組前進寬度
        if (stretch.Length > 0 && !WidthLike(stretch, "Normal", "Medium", "5"))
            unreadable ??= $"FontStretch=\"{Clip(stretch)}\" selects a face this tool does not measure";

        // ⚠ LayoutOracle 實測：Display 模式把每個字的寬度對齊到整數像素，跟線性加總（Ideal 模式，WPF 的預設）差到 −37% ~ +45%。
        //   要用字型 hdmx 表裡各像素大小的 hinting 寬度量（WpfOracle --display：有資料的大小每一組都一樣），沒有就量不到。
        var display = WidthLike(formatting, "Display");
        if (formatting.Length > 0 && !display && !WidthLike(formatting, "Ideal"))
            unreadable ??= $"TextFormattingMode=\"{Clip(formatting)}\" is not statically readable";

        // 字距是照 WPF 的預設（開著）量的；關掉時字會比我們量的寬 —— 不猜
        if (kerning.Length > 0 && !WidthLike(kerning, "True"))
            unreadable ??= "Typography.Kerning is turned off, which this tool does not model";

        if (weightText.Length > 0 && !FontResolver.TryParseWeight(weightText, out _))
            unreadable ??= $"FontWeight=\"{Clip(weightText)}\" is not a weight this tool can read";

        // xml:lang 與 Language 是同一個屬性，會繼承。App 在程式碼裡改預設值（常見於在地化的 App）時這裡看不到 ——
        // 設定檔的 elementLanguage 處理那種情形。
        // 量過的佈景：範本裡畫字的 TextBlock 自己設了字型（MaterialDesign 的 TabItem 標題 14 Medium），
        // 專案設在控制項上的字型影響不到它
        if (headerKey is null && Layout.ChromeTable.IsWpf(el)
            && styles.TemplateOf(el) is { Kind: TemplateKind.Theme, Theme: { } theme } && theme.TargetType == el.Name.LocalName)
        {
            if (theme.TextFontFamily is { } f) family = f;
            if (theme.TextFontSize is { } ts) size = ts;
            if (theme.TextFontWeight is { } tw) weightText = Layout.ThemeProfiles.WeightName(tw);
        }

        var language = defaultLanguage;
        for (var cur = el; cur is not null; cur = cur.Parent)
        {
            // 資安稽核 F49：大元素（十萬個屬性的根元素）的屬性查找有索引，不是每個位置都從頭掃
            var raw = XmlLookup.Attribute(cur, XmlLang)?.Value ?? XmlLookup.Attribute(cur, LanguageAttribute)?.Value;
            if (raw is null) continue;
            if (raw.TrimStart().StartsWith('{')) unreadable ??= "Language is not statically readable";
            else language = raw.Trim();
            break;
        }

        return new FontSpec(
            family, size, FontResolver.ParseWeight(weightText), FontResolver.ParseStyle(styleText), unreadable)
        {
            Language = language,
            Display = display,
        };
    }

    private static readonly XName XmlLang = XNamespace.Xml + "lang";
    private static readonly XName LanguageAttribute = "Language";

    /// <summary>值的原文寫進原因時最多幾個字元。真實的字型屬性值是幾個字；原因字串會跟著每個位置進報告與記憶體。</summary>
    internal const int MaxQuotedValue = 200;

    /// <summary>引用另一個原因（<see cref="Resolved.Why"/>）時最多幾個字元。真實的原因最長幾百字（宿主視窗們的值、檔名）。</summary>
    internal const int MaxQuotedReason = 2_000;

    /// <summary>
    /// ⚠ 資安稽核 F46：容器或樣式上一個幾 MB 的 FontSize，每個繼承它的位置都把整串複製進自己的原因 ——
    ///   兩萬個位置就是幾十 GB。超過上限的只留開頭，並寫出原本多長；正常長度的值原樣照舊。
    /// </summary>
    internal static string? Clip(string? text, int max = MaxQuotedValue) =>
        text is null || text.Length <= max ? text
            : text[..max] + "... (" + text.Length.ToString(CultureInfo.InvariantCulture) + " characters)";

    private static bool WidthLike(string v, params string[] options)
    {
        foreach (var o in options)
            if (v.Trim().Equals(o, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>WPF 的 FontSize 可以帶單位：12、12px、9pt、0.5in、1cm。內部一律換成 DIP（px）。</summary>
    internal static bool TryFontSize(string v, out double px)
    {
        px = 0;
        var t = v.Trim();
        var factor = 1.0;

        foreach (var (unit, f) in new (string, double)[] { ("px", 1.0), ("pt", 96.0 / 72.0), ("in", 96.0), ("cm", 96.0 / 2.54) })
        {
            if (!t.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) continue;
            t = t[..^unit.Length].Trim();
            factor = f;
            break;
        }

        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || !double.IsFinite(n) || n <= 0)
            return false;

        px = n * factor;
        return true;
    }
}

/// <summary>文字在畫面上實際長什麼樣 —— 量寬度之前要先套的規則。</summary>
public static class TextRules
{
    /// <summary>
    /// 內容字串裡的底線是**快速鍵標記**、不會畫出來的元素（LayoutOracle 實測：
    /// <c>Content="_Save"</c> 的 Button 跟 <c>Content="Save"</c> 一樣寬）。
    /// TextBlock、ListBoxItem、ComboBoxItem、StatusBarItem、ContentControl 則會把底線畫出來。
    /// </summary>
    private static readonly string[] AccessKeyElements =
        ["Button", "Label", "CheckBox", "RadioButton", "GroupBox", "TabItem", "MenuItem", "Expander"];

    public static bool UsesAccessKey(string elementLocalName)
    {
        foreach (var s in AccessKeyElements)
            if (elementLocalName.EndsWith(s, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// 畫面上實際顯示的文字。快速鍵元素：第一個單獨的底線不顯示，連續兩個底線顯示成一個。
    /// </summary>
    /// <summary>樣式把字串內容轉成大寫或小寫時，畫面上的字（MahApps 用的是目前文化的規則；寬度上跟不變文化的轉法一樣）。</summary>
    public static string Cased(string text, Layout.TextCasing casing) => casing switch
    {
        Layout.TextCasing.Upper => text.ToUpperInvariant(),
        Layout.TextCasing.Lower => text.ToLowerInvariant(),
        _ => text,
    };

    public static string Display(string elementLocalName, string text)
    {
        if (!UsesAccessKey(elementLocalName) || !text.Contains('_', StringComparison.Ordinal)) return text;

        var sb = new System.Text.StringBuilder(text.Length);
        var markerUsed = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '_') { sb.Append(text[i]); continue; }

            if (i + 1 < text.Length && text[i + 1] == '_') { sb.Append('_'); i++; continue; }
            if (!markerUsed) { markerUsed = true; continue; }
            sb.Append('_');
        }
        return sb.ToString();
    }

    /// <summary>
    /// XAML 會把元素內容裡的連續空白（含換行與縮排）收成一個空格，頭尾去掉。
    /// 第一版只做 Trim，於是排版成多行的 TextBlock 內容被連同縮排一起量，報出假的溢出。
    /// </summary>
    public static string CollapseWhitespace(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) { pendingSpace = sb.Length > 0; continue; }
            if (pendingSpace) { sb.Append(' '); pendingSpace = false; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// 元素的文字內容，照 XAML 的空白規則處理：預設把連續空白收成一個空格；
    /// 元素自己或**任何一層祖先**宣告了 <c>xml:space="preserve"</c> 時原樣保留。
    ///
    /// ⚠ 實查 ScreenToGif：字串字典在根元素上寫 <c>xml:space="preserve"</c>，字串裡用
    ///   <c>&amp;#x0d;</c> 換行。第一版只看元素自己的屬性，把換行吃掉、兩行當成一長行量 ——
    ///   連帶把旁邊的欄算窄，報出一個假的溢出。
    /// </summary>
    private static readonly XName XmlSpace = XNamespace.Xml + "space";

    public static string ElementText(System.Xml.Linq.XElement element)
    {
        for (var e = element; e is not null; e = e.Parent)
        {
            var space = XmlLookup.Attribute(e, XmlSpace)?.Value;
            if (space == "preserve") return element.Value;
            if (space == "default") break;
        }
        return CollapseWhitespace(element.Value);
    }

    /// <summary>
    /// 看起來是向量路徑資料（<c>M8.59,16.58L13.17,12…</c>）而不是文字。
    /// 圖示常常這樣塞在 Content 或字串資源裡；它有字母，但不是給人讀的，也不是翻譯對象。
    /// </summary>
    public static bool IsPathData(string text)
    {
        var t = text.Trim();
        if (t.Length < 8 || t[0] is not ('M' or 'm' or 'F')) return false;

        var digits = 0;
        foreach (var c in t)
        {
            if (char.IsDigit(c)) { digits++; continue; }
            if (c is ' ' or ',' or '.' or '-' or '+' or 'e' or 'E') continue;
            if ("MmLlHhVvCcSsQqTtAaZzF".Contains(c, StringComparison.Ordinal)) continue;
            return false;
        }
        // 數字要佔大宗（空白不算）：路徑資料是「指令字母 + 一堆座標」
        return digits * 2 >= t.Count(c => c != ' ');
    }

    /// <summary>依明寫的換行切開。多行文字的寬度是**最寬的那一行**，不是整串加起來。</summary>
    public static string[] Lines(string text) =>
        text.Contains('\n', StringComparison.Ordinal) || text.Contains('\r', StringComparison.Ordinal)
            ? text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None)
            : [text];

    /// <summary>
    /// 字串裡有沒有執行期才填值的格式佔位（<c>{0}</c>、<c>{0:N2}</c>、<c>{name}</c>、<c>%s</c>、<c>%1$d</c>）。
    /// 有的話實際顯示的長度靜態不可知 —— 量佔位符本身的寬度沒有意義。
    /// </summary>
    public static bool HasPlaceholder(string text)
    {
        // ⚠ 資安稽核 F38：每個 { 都往後找 }。沒有 } 時每次都掃到字串尾，「a{a{a{…」是大括號個數的平方。
        //   記住找到的那個 }（或「後面沒有了」）：它之前沒有別的 }，下一個 { 只要還在它前面，答案就是它
        var nextClose = -2;   // -2：還沒找過；-1：後面沒有 }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (c == '{')
            {
                if (i + 1 < text.Length && text[i + 1] == '{') { i++; continue; }   // {{ 是跳脫
                if (nextClose == -2 || (nextClose >= 0 && nextClose < i + 1)) nextClose = text.IndexOf('}', i + 1);
                var close = nextClose;
                if (close > i + 1 && close - i <= 40 && IsPlaceholderBody(text.AsSpan(i + 1, close - i - 1)))
                    return true;
            }
            else if (c == '%' && i + 1 < text.Length)
            {
                var j = i + 1;
                while (j < text.Length && (char.IsDigit(text[j]) || text[j] == '$')) j++;
                if (j < text.Length && text[j] is 's' or 'd' or 'f' or 'u' or 'i' or 'x' or '@')
                {
                    // "50% discount" 的 %  後面接空白再接字母不算；緊接著才算
                    if (j > i + 1 || !(j + 1 < text.Length && char.IsLetter(text[j + 1]))) return true;
                }
            }
        }
        return false;
    }

    private static bool IsPlaceholderBody(ReadOnlySpan<char> body)
    {
        if (body.Length == 0) return false;
        // {0} {12:N2} {0,-10} {name} {user.name}
        var head = body;
        var cut = body.IndexOfAny(':', ',');
        if (cut >= 0) head = body[..cut];
        if (head.Length == 0) return false;
        foreach (var ch in head)
            if (!(char.IsLetterOrDigit(ch) || ch is '_' or '.')) return false;
        return true;
    }
}

/// <summary>
/// 安全地載入 XML：不處理 DTD、不解析外部實體、不收巢狀太深的檔案。
/// 工具跑在 CI 上、讀的是任意 repo 的檔案 —— 包括陌生人送來的 pull request。
/// </summary>
public static class SafeXml
{
    /// <summary>
    /// 超過這個深度的檔案當成解析錯誤。真實的 XAML 不會超過一百層。
    /// ⚠ 沒有這個上限時，一個巢狀 100,000 層、1.7 MB 的檔案讓 budget 與 check 都跑超過 170 秒沒結束 ——
    ///   CI 上就是一個 PR 讓整條管線卡到逾時。深度在串流時就量，還沒建出整棵樹之前。
    /// </summary>
    public const int MaxDepth = 512;

    public static System.Xml.Linq.XDocument Load(string path, bool lineInfo = false)
    {
        var settings = new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
        };

        using (var probe = System.Xml.XmlReader.Create(path, settings))
            while (probe.Read())
                if (probe.Depth > MaxDepth)
                    throw new System.Xml.XmlException($"elements are nested more than {MaxDepth} deep");

        using var reader = System.Xml.XmlReader.Create(path, settings);
        return System.Xml.Linq.XDocument.Load(
            reader, lineInfo ? System.Xml.Linq.LoadOptions.SetLineInfo : System.Xml.Linq.LoadOptions.None);
    }
}
