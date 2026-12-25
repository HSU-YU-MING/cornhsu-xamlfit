using System.Xml.Linq;

namespace XamlFit.Core.Xaml;

/// <summary>屬性解析的三種結果。⚠ <see cref="Unreadable"/> 與 <see cref="NotSet"/> 一定要分開。</summary>
public enum ResolveKind
{
    /// <summary>沒有任何地方設定它 —— 用預設值是對的。</summary>
    NotSet,
    /// <summary>讀到了確定的值。</summary>
    Value,
    /// <summary>
    /// **有人設定了它，但值靜態讀不出來**（綁定、專案外的樣式、同名定義互相矛盾…）。
    /// ⚠ 這時用預設值是**錯的**：`Width="{Binding W}"` 當成沒寫 Width，會跳過它去用外層
    ///   更寬的上界；`FontFamily="{StaticResource UiFont}"` 當成沒寫，會拿預設字型去量。
    ///   兩者都是算出一個看起來很真的錯數字。
    /// </summary>
    Unreadable,
}

public readonly record struct Resolved(ResolveKind Kind, string? Value = null, string? Why = null)
{
    public static readonly Resolved NotSet = new(ResolveKind.NotSet);
    public static Resolved Of(string value) => new(ResolveKind.Value, value);
    public static Resolved Unknown(string why) => new(ResolveKind.Unreadable, null, why);
    public bool IsValue => Kind == ResolveKind.Value;
    public bool IsUnreadable => Kind == ResolveKind.Unreadable;
}

/// <summary>掛在 XDocument 上，讓元素查得到自己來自哪個檔。</summary>
public sealed record SourceFile(string Path);

public enum TemplateKind
{
    /// <summary>用的是佈景的預設範本 —— 內距表適用。</summary>
    Default,
    /// <summary>專案自己換了範本，而且我們拿得到那個範本。</summary>
    Custom,
    /// <summary>範本被換掉了、或可能被換掉了，但我們看不到換成什麼。</summary>
    Unknown,
    /// <summary>範本來自控制項函式庫的佈景（MahApps、MaterialDesign），而且那個佈景量過（<see cref="TemplateInfo.Theme"/>）。</summary>
    Theme,
}

/// <param name="Template">Kind 是 Custom 時的 ControlTemplate 元素。</param>
public readonly record struct TemplateInfo(TemplateKind Kind, XElement? Template, string Why)
{
    /// <summary>
    /// 同一個樣式在專案裡有好幾份定義（每個佈景一份）時的全部候選；null 元素代表「那一份沒換範本」。
    /// 呼叫端要對每一個都算內距，**結果一致才採用** —— 深色與淺色佈景的範本通常只差在顏色。
    /// 只有一個候選時是 null。
    /// </summary>
    public IReadOnlyList<XElement?>? Alternatives { get; init; }

    /// <summary>Kind 是 Theme 時：佈景裡那個樣式量到的 chrome、字型與大小寫。</summary>
    public Layout.ThemeControl? Theme { get; init; }

    public static TemplateInfo Default => new(TemplateKind.Default, null, "");
    public static TemplateInfo FromTheme(Layout.ThemeControl theme, string from) => new(TemplateKind.Theme, null, from) { Theme = theme };
    public static TemplateInfo Custom(XElement template, string from) => new(TemplateKind.Custom, template, from);
    public static TemplateInfo Unknown(string why) => new(TemplateKind.Unknown, null, why);
}

/// <summary>
/// 樣式與數值資源的解析，給版面與字型屬性用。
///
/// ── 作用域 ──
///
/// XAML 的資源查找是**有作用域**的：從元素自己往上，每一層的 <c>Resources</c> 都查，
/// 都沒有才到 Application 與它合併的資源字典。別的視窗的 <c>Window.Resources</c> 看不到。
///
/// 第一版把全專案的樣式攤成一個扁平的表，後來改成「同名時要一致才採用」——
/// 兩個都錯。實跑 QuillNest：每個對話框在自己的 <c>Window.Resources</c> 裡各定義一份
/// <c>&lt;Style TargetType="Border"&gt;</c>，扁平表把 16 份全部當成候選，然後因為它們不一致
/// 而把**每一個** Border 的 Padding 都判成讀不出來（89 個位置）。
///
/// 現在：
///   1. **語彙範圍**：元素自己與祖先的 <c>Resources</c>，直接從文件讀，最近的贏。
///   2. **全域**：根元素是 <c>Application</c> 或 <c>ResourceDictionary</c> 的檔案裡的頂層資源
///      （假設資源字典檔都被合併進應用程式 —— 這是近似，所以同名的多個定義仍然要一致才採用）。
///   3. 都找不到的鍵：定義在專案外，值是**不知道**，不是「沒設定」。
/// </summary>
public sealed class StyleIndex
{
    private sealed record StyleRecord(
        string File, string? Key, string? TargetType,
        string? BasedOnKey, string? BasedOnType, bool BasedOnUnreadable,
        Dictionary<string, string> Setters,
        bool SetsTemplate, XElement? Template, string? TemplateKey,
        XElement? Origin)
    {
        /// <summary>不是專案裡的樣式，是量過的佈景裡的（<see cref="ThemeOfFile"/>）。</summary>
        public Layout.ThemeControl? Theme { get; init; }
    }

    private readonly Dictionary<string, List<StyleRecord>> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<StyleRecord>> _implicit = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(string File, string Value)>> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(string File, XElement Template)>> _templates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(string File, XElement Template)>> _dataTemplates = new(StringComparer.Ordinal);

    /// <summary>
    /// 解析到 DataTemplate 資源的屬性值（ContentTemplate="{StaticResource K}"）回傳成這個前綴 + 編號：
    /// 呼叫端照舊看到「有設定、是個值」（跟之前的「讀不出來」一樣不會拿它去量），
    /// <see cref="DataTemplateOf"/> 再把編號換回範本元素 —— 樣式鏈、隱含樣式、同檔優先的規則都不用重寫一份。
    /// </summary>
    private const string DataTemplateToken = "\u0001DataTemplate#";
    private readonly List<XElement> _dataTemplateById = [];
    private readonly Dictionary<XElement, int> _dataTemplateIds = new(ReferenceEqualityComparer.Instance);

    private static readonly XName XKey = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");

    private List<string> _projectDirs = [];

    /// <summary>垂直捲軸的寬度（DIP）。範本裡常見
    /// <c>MinWidth="{DynamicResource {x:Static SystemParameters.VerticalScrollBarWidthKey}}"</c>
    /// —— WPF 自己的 ComboBox 範本就是這樣留出下拉按鈕的位置。由掃描器從內距表設定。</summary>
    public double? SystemScrollBarWidth { get; set; }

    /// <summary>
    /// 繼承屬性一路查到檔案的根元素都沒人設定時，問「裝這個檔案的視窗」設了什麼。
    /// UserControl／Page 的字型是從宿主視窗繼承來的，而那個視窗在別的檔案裡。
    /// 由掃描器提供；沒設定就當成沒人設定。
    /// </summary>
    public Func<XElement, string, Resolved>? InheritedFromHost { get; set; }

    /// <summary>
    /// 檔案 → 套在它身上、而且量過的控制項函式庫佈景（掃描器設定）。
    /// 專案裡找不到的樣式鍵、沒有專案隱含樣式的控制項，就去佈景裡找：它的樣式設了哪些字型屬性、範本吃掉多寬、
    /// 文字會不會被轉成大寫，都是 prototype/ThemeChrome 量過的。沒量過的佈景（或版本不同）維持「不知道」。
    /// </summary>
    public Func<string, Layout.ThemeProfile?>? ThemeOfFile { get; set; }

    /// <summary>佈景樣式的大小寫設定在虛擬樣式裡用的 setter 名（MahApps 的附加屬性 ControlsHelper.ContentCharacterCasing）。</summary>
    public const string CasingSetter = "ContentCharacterCasing";

    private readonly Dictionary<(Layout.ThemeProfile, string, bool), StyleRecord> _themeRecords = [];

    /// <summary>
    /// 控制項的樣式把字串內容畫成大寫／小寫嗎（MahApps 的 ControlsHelper.ContentCharacterCasing，
    /// 本地寫的、專案樣式設的、佈景樣式量到的）。讀不出來（綁定）時當成大寫 —— 大寫通常比較寬。
    /// </summary>
    public Layout.TextCasing CasingOf(XElement element)
    {
        string? raw = element.Attributes().FirstOrDefault(a => a.Name.LocalName == "ControlsHelper." + CasingSetter)?.Value;
        if (raw is null)
        {
            var r = ResolveEx(element, CasingSetter, inheritable: false);
            if (r.IsUnreadable) return Layout.TextCasing.Upper;
            raw = r.IsValue ? r.Value : null;
        }
        return raw?.Trim() switch
        {
            null => Layout.TextCasing.AsIs,
            var v when v.Equals("Upper", StringComparison.OrdinalIgnoreCase) => Layout.TextCasing.Upper,
            var v when v.Equals("Lower", StringComparison.OrdinalIgnoreCase) => Layout.TextCasing.Lower,
            var v when v.Equals("Normal", StringComparison.OrdinalIgnoreCase) => Layout.TextCasing.AsIs,
            _ => Layout.TextCasing.Upper,
        };
    }

    private StyleRecord? ThemeRecord(string file, string name, bool keyed)
    {
        if (ThemeOfFile?.Invoke(file) is not { } theme) return null;
        if (!(keyed ? theme.Styles : theme.Controls).TryGetValue(name, out var control)) return null;
        if (_themeRecords.TryGetValue((theme, name, keyed), out var cached)) return cached;

        var setters = new Dictionary<string, string>(StringComparer.Ordinal);
        if (control.FontFamily is { } family) setters["FontFamily"] = family;
        if (control.FontSize is { } size) setters["FontSize"] = Layout.ThemeProfiles.Number(size);
        if (control.FontWeight is { } weight) setters["FontWeight"] = Layout.ThemeProfiles.WeightName(weight);
        setters[CasingSetter] = control.Casing switch
        {
            Layout.TextCasing.Upper => "Upper",
            Layout.TextCasing.Lower => "Lower",
            _ => "Normal",
        };
        var record = new StyleRecord($"({theme.Id})", keyed ? name : null, control.TargetType, null, null, false, setters,
            false, null, null, null)
        { Theme = control };
        _themeRecords[(theme, name, keyed)] = record;
        return record;
    }

    private static readonly XName XClass = XName.Get("Class", "http://schemas.microsoft.com/winfx/2006/xaml");

    /// <summary>
    /// 元素上某個屬性的原始寫法解成值（字面值、資源引用、認得的系統參數）。
    /// 給沒有樣式可言的東西用（<c>ColumnDefinition</c> 的 Width／MinWidth／MaxWidth）。
    /// </summary>
    public Resolved AttributeValue(XElement element, string attribute) =>
        element.Attribute(attribute)?.Value is { } raw ? ValueOf(raw, element, FileOf(element)) : Resolved.NotSet;

    /// <summary>
    /// 告訴索引每個應用程式的根目錄（App.xaml 所在的目錄）。
    ///
    /// 一個 repo 裡常有好幾個應用程式，各有自己的 <c>Themes/ComboBox.xaml</c>
    /// （實查 ScreenToGif：主程式與翻譯工具各一份）。全域資源只在**同一個應用程式**裡找；
    /// 那裡找不到才退回全專案（執行期才用程式碼合併進來的佈景會落在這裡）。
    /// </summary>
    public void SetProjectDirectories(IEnumerable<string> appDirectories) =>
        _projectDirs = [.. appDirectories.Distinct(StringComparer.Ordinal).OrderByDescending(d => d.Length)];

    private string ProjectOf(string file)
    {
        foreach (var dir in _projectDirs)
            if (file.StartsWith(dir, StringComparison.Ordinal)) return dir;
        return "";
    }

    /// <summary>會從祖先繼承、而且可以用附加屬性寫法設在容器上的屬性。</summary>
    private static readonly HashSet<string> FontProperties = new(StringComparer.Ordinal)
    {
        "FontFamily", "FontSize", "FontWeight", "FontStyle", "FontStretch",
    };

    public int NamedCount => _byKey.Count;
    public int ImplicitCount => _implicit.Count;

    // ───────────────────────── 建立全域索引 ─────────────────────────

    /// <summary>
    /// 把一個檔案的**應用程式層級**資源加進全域索引。只有 Application 與資源字典檔有；
    /// 視窗與控制項自己的 Resources 是語彙範圍的，解析時直接從文件讀。
    /// </summary>
    public void Add(XDocument doc, string file = "")
    {
        if (doc.Root is not { } root) return;

        if (root.Name.LocalName == "ResourceDictionary")
        {
            IndexDictionary(root, file);
            return;
        }

        if (root.Name.LocalName.EndsWith("Application", StringComparison.Ordinal))
            foreach (var holder in root.Elements().Where(IsResourcesHolder))
                foreach (var dictionary in EntriesOf(holder))
                    IndexEntry(dictionary, file);
    }

    private void IndexDictionary(XElement dictionary, string file)
    {
        foreach (var entry in FlattenDictionary(dictionary)) IndexEntry(entry, file);
    }

    private void IndexEntry(XElement entry, string file)
    {
        var local = entry.Name.LocalName;

        if (local == "Style")
        {
            var record = ReadStyle(entry, file, origin: null);
            if (record.Key is not null) Append(_byKey, record.Key, record);
            else if (record.TargetType is not null) Append(_implicit, record.TargetType, record);
            return;
        }

        if (entry.Attribute(XKey)?.Value is not { Length: > 0 } key) return;

        if (local == "ControlTemplate")
        {
            if (!_templates.TryGetValue(key, out var list)) _templates[key] = list = [];
            list.Add((file, new XElement(entry)));
            return;
        }

        if (local == "DataTemplate")
        {
            if (!_dataTemplates.TryGetValue(key, out var list)) _dataTemplates[key] = list = [];
            list.Add((file, new XElement(entry)));
            return;
        }

        if (ValueOfResource(entry) is { } value)
        {
            if (!_values.TryGetValue(key, out var list)) _values[key] = list = [];
            list.Add((file, value));
        }
    }

    private static void Append(Dictionary<string, List<StyleRecord>> map, string key, StyleRecord r)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(r);
    }

    private static bool IsResourcesHolder(XElement e) =>
        e.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal);

    /// <summary>Resources 屬性元素裡的項目（穿過包在外面的 ResourceDictionary 與行內的合併字典）。</summary>
    private static IEnumerable<XElement> EntriesOf(XElement holder)
    {
        foreach (var child in holder.Elements())
        {
            if (child.Name.LocalName == "ResourceDictionary")
                foreach (var e in FlattenDictionary(child)) yield return e;
            else
                yield return child;
        }
    }

    private static IEnumerable<XElement> FlattenDictionary(XElement dictionary)
    {
        foreach (var child in dictionary.Elements())
        {
            if (child.Name.LocalName.EndsWith(".MergedDictionaries", StringComparison.Ordinal))
            {
                // 行內寫內容的合併字典（少見）。帶 Source 的指向別的檔案 —— 那個檔案自己會被索引。
                foreach (var merged in child.Elements().Where(m => m.Name.LocalName == "ResourceDictionary"))
                    foreach (var e in FlattenDictionary(merged)) yield return e;
                continue;
            }
            if (child.Name.LocalName.Contains('.', StringComparison.Ordinal)) continue;
            yield return child;
        }
    }

    /// <summary>有直接文字值的資源（Double、Thickness、GridLength、FontFamily、String…）。物件型的回 null。</summary>
    private static string? ValueOfResource(XElement entry) =>
        !entry.HasElements && !string.IsNullOrWhiteSpace(entry.Value) ? entry.Value.Trim() : null;

    private static StyleRecord ReadStyle(XElement style, string file, XElement? origin)
    {
        var setters = new Dictionary<string, string>(StringComparer.Ordinal);
        var setsTemplate = false;
        XElement? template = null;
        string? templateKey = null;
        var targetType = NormalizeType(style.Attribute("TargetType")?.Value);

        // 直接寫在 <Style> 裡，或包在 <Style.Setters> 裡（觸發器裡的不算）
        foreach (var setter in style.Elements()
                     .SelectMany(e => e.Name.LocalName == "Style.Setters" ? e.Elements() : [e])
                     .Where(e => e.Name.LocalName == "Setter"))
        {
            var prop = setter.Attribute("Property")?.Value;
            if (prop is null) continue;

            // 「Control.FontSize」→ FontSize；「hc:IconElement.Width」是附加屬性，不是這個元素的 Width
            var name = PropertyName.Normalize(prop, targetType);

            if (name == "Template")
            {
                setsTemplate = true;
                template = setter.Elements().FirstOrDefault(e => e.Name.LocalName == "Setter.Value")
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName == "ControlTemplate");
                // 全域索引活得比文件久：複製一份，不要把整份 XDocument 拖著
                if (template is not null && origin is null) template = new XElement(template);
                templateKey = ResourceKeyOf(setter.Attribute("Value")?.Value);
                continue;
            }

            // 值用屬性元素寫（<Setter.Value>…）的，內容是物件不是字串 —— 記成讀不出來
            setters[name] = setter.Attribute("Value")?.Value ?? "{complex}";
        }

        // BasedOn="{StaticResource K}" → K；BasedOn="{StaticResource {x:Type Button}}" → 這個型別的隱含樣式
        var basedOnRaw = style.Attribute("BasedOn")?.Value;
        var basedOnKey = ResourceKeyOf(basedOnRaw);
        var basedOnType = basedOnKey is null && basedOnRaw is not null ? TypeKeyOf(basedOnRaw) : null;

        return new StyleRecord(
            file, KeyOf(style), targetType,
            basedOnKey, basedOnType, basedOnRaw is not null && basedOnKey is null && basedOnType is null,
            setters, setsTemplate, template, templateKey, origin);
    }

    /// <summary>樣式的鍵。<c>x:Key="{x:Type Button}"</c> 等於沒有鍵（隱含樣式）。</summary>
    private static string? KeyOf(XElement entry)
    {
        var key = entry.Attribute(XKey)?.Value;
        return key is null || TypeKeyOf(key) is not null ? null : key;
    }

    /// <summary>「{x:Type Button}」或「{StaticResource {x:Type Button}}」裡的型別名。</summary>
    private static string? TypeKeyOf(string raw)
    {
        var marker = raw.IndexOf("x:Type", StringComparison.Ordinal);
        if (marker < 0) return null;
        var rest = raw[(marker + "x:Type".Length)..].Trim();
        var end = rest.IndexOf('}');
        if (end < 0) return null;
        var name = rest[..end].Trim();
        if (name.StartsWith("TypeName=", StringComparison.Ordinal)) name = name["TypeName=".Length..].Trim();
        var colon = name.LastIndexOf(':');
        name = colon >= 0 ? name[(colon + 1)..] : name;
        return name.Length > 0 ? name : null;
    }

    // ───────────────────────── 語彙範圍 ─────────────────────────

    private sealed class LexicalScope
    {
        public static readonly LexicalScope Empty = new();
        public Dictionary<string, XElement> ByKey { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, XElement> ImplicitStyles { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>元素自己的 Resources。結果掛在元素上當快取 —— 每個位置都會往上查好幾次。</summary>
    private static LexicalScope ScopeOf(XElement owner)
    {
        if (owner.Annotation<LexicalScope>() is { } cached) return cached;

        var scope = LexicalScope.Empty;
        foreach (var holder in owner.Elements().Where(IsResourcesHolder))
        {
            foreach (var entry in EntriesOf(holder))
            {
                if (ReferenceEquals(scope, LexicalScope.Empty)) scope = new LexicalScope();

                if (entry.Name.LocalName == "Style" && KeyOf(entry) is null)
                {
                    if (NormalizeType(entry.Attribute("TargetType")?.Value) is { } type)
                        scope.ImplicitStyles[type] = entry;
                }
                else if (entry.Attribute(XKey)?.Value is { Length: > 0 } key)
                {
                    scope.ByKey[key] = entry;
                }
            }
        }

        owner.AddAnnotation(scope);
        return scope;
    }

    /// <summary>
    /// 範本被複製出來單獨算內距時，複本的根元素掛這個：資源查找走到複本頂端後，從原本的控制項繼續往上。
    /// ⚠ 沒有它的話，複本裡的元素只看得到全域的樣式 —— 視窗或 Grid 自己的資源裡定義的捲軸樣式被漏掉，
    ///   LayoutOracle 實測一個 OverridesDefaultStyle、寬 24 的捲軸被當成系統寬度，多算 6.5 px。
    /// </summary>
    public sealed record LexicalContinuation(XElement From);

    private static XElement? Up(XElement e) => e.Parent ?? e.Annotation<LexicalContinuation>()?.From;

    private static XElement? FindLexical(XElement from, string key)
    {
        for (XElement? cur = from; cur is not null; cur = Up(cur))
            if (ScopeOf(cur).ByKey.TryGetValue(key, out var found)) return found;
        return null;
    }

    /// <param name="skip">找「同型別的外層隱含樣式」時用：跳過這一個（它自己）。</param>
    private static XElement? FindLexicalImplicit(XElement from, string type, XElement? skip = null)
    {
        for (XElement? cur = from; cur is not null; cur = Up(cur))
            if (ScopeOf(cur).ImplicitStyles.TryGetValue(type, out var found) && !ReferenceEquals(found, skip))
                return found;
        return null;
    }

    /// <summary>同一個檔案裡的定義優先；再來是同一個應用程式裡的；都沒有才看全專案。</summary>
    private List<T> SameFileFirst<T>(List<T> all, Func<T, string> fileOf, string file)
    {
        if (all.Count <= 1) return all;

        var same = all.Where(s => fileOf(s) == file).ToList();
        if (same.Count > 0) return same;

        if (_projectDirs.Count > 0)
        {
            var project = ProjectOf(file);
            var sameProject = all.Where(s => ProjectOf(fileOf(s)) == project).ToList();
            if (sameProject.Count > 0) return sameProject;
        }

        return all;
    }

    /// <summary>從 <paramref name="from"/> 的位置看出去，鍵是 <paramref name="key"/> 的樣式有哪些候選。
    /// null = 這個鍵不在專案裡（或它不是樣式）。</summary>
    private List<StyleRecord>? StylesByKey(XElement? from, string key, string file)
    {
        if (from is not null && FindLexical(from, key) is { } lexical)
            return lexical.Name.LocalName == "Style" ? [Lexical(lexical, file)] : null;

        if (_byKey.TryGetValue(key, out var all)) return SameFileFirst(all, s => s.File, file);
        return ThemeRecord(file, key, keyed: true) is { } theme ? [theme] : null;
    }

    /// <param name="self">找「同型別的外層隱含樣式」時（BasedOn="{StaticResource {x:Type Button}}"）
    /// 要跳過發問的那個樣式自己，否則它會以自己為基底繞圈。</param>
    private List<StyleRecord> ImplicitStyles(XElement? from, string type, string file, StyleRecord? self = null)
    {
        if (from is not null && FindLexicalImplicit(from, type, self?.Origin) is { } lexical)
            return [Lexical(lexical, file)];

        // 專案裡沒有：佈景的隱含樣式（以型別為基底的專案樣式，基底也是它）
        List<StyleRecord> Theme() => ThemeRecord(file, type, keyed: false) is { } t ? [t] : [];

        if (!_implicit.TryGetValue(type, out var all)) return Theme();

        var others = self is null ? all : all.Where(s => !ReferenceEquals(s, self)).ToList();

        // 應用程式層級的樣式問「我的基底是誰」：只有**自己不是**以型別為基底的那些才算
        if (self is not null && BasesItselfOnItsType(self))
            others = others.Where(s => !BasesItselfOnItsType(s)).ToList();

        return others.Count == 0 ? Theme() : SameFileFirst(others, s => s.File, file);
    }

    /// <summary>文件裡的樣式元素 → 紀錄。掛在元素上當快取：同一個樣式會被每個用到它的元素、每個屬性各問一次。</summary>
    private static StyleRecord Lexical(XElement style, string file)
    {
        if (style.Annotation<StyleRecord>() is { } cached) return cached;
        var record = ReadStyle(style, file, style);
        style.AddAnnotation(record);
        return record;
    }

    /// <summary>
    /// 會套到這個元素身上的隱含樣式。
    ///
    /// ⚠ 帶 <c>x:Class</c> 的根元素實際型別是它的**子類別**
    ///   （<c>&lt;Window x:Class="App.MainWindow"&gt;</c> 是 MainWindow 不是 Window），
    ///   而隱含樣式只套用到型別完全相同的元素 —— App.xaml 裡的 <c>&lt;Style TargetType="Window"&gt;</c>
    ///   套不到它身上（這是 WPF 的經典陷阱）。
    ///   例外是自訂控制項的**佈景樣式**（<c>Themes/Generic.xaml</c>）：那是透過 DefaultStyleKey 找的，
    ///   子類別會繼承。實查 ScreenToGif：每個視窗都是 <c>&lt;n:ExWindow x:Class=…&gt;</c>，
    ///   範本定義在 Themes/Generic.xaml。
    /// </summary>
    private List<StyleRecord> ImplicitFor(XElement element, string file)
    {
        var type = element.Name.LocalName;
        if (XmlLookup.Attribute(element, XClass) is null) return ImplicitStyles(element, type, file);

        return _implicit.TryGetValue(type, out var all)
            ? SameFileFirst(all.Where(s => IsThemeStyleFile(s.File)).ToList(), s => s.File, file)
            : [];
    }

    private static bool IsThemeStyleFile(string file) =>
        file.EndsWith("Themes/Generic.xaml", StringComparison.OrdinalIgnoreCase)
        || file.Equals("Generic.xaml", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 一個**不在 XAML 裡**的元素（DataGrid 自己產生的欄標題）從 <paramref name="from"/> 的位置看得到的隱含樣式裡，
    /// 某個 setter 的值（含 BasedOn 鏈）。沒有隱含樣式、或樣式沒設這個屬性 → NotSet。
    /// </summary>
    public Resolved ImplicitSetter(XElement from, string targetType, string property)
    {
        var file = FileOf(from);
        var setterName = PropertyName.Normalize(property);
        var styles = ImplicitStyles(from, targetType, file);
        return FromStyles(styles, setterName, file);
    }

    /// <summary>
    /// 只看**應用程式層級**（App.xaml 與資源字典檔）的隱含樣式。DataTemplate 裡不是控制項的元素（TextBlock）
    /// 找隱含樣式時停在範本的邊界，視窗、Grid 自己 Resources 裡的不會套進去，App 層級的會
    /// （LayoutOracle --wrap「template: … implicit TextBlock style」：視窗、Grid 的 FontSize=20 沒套、App 的有套）。
    /// </summary>
    public Resolved ApplicationImplicitSetter(string targetType, string property, string file)
    {
        var setterName = PropertyName.Normalize(property);
        var styles = ImplicitStyles(null, targetType, file);
        return FromStyles(styles, setterName, file);
    }

    /// <summary>
    /// 那個隱含樣式（含 BasedOn 鏈）有沒有可能換掉範本。範本寫在 <c>&lt;Setter.Value&gt;</c> 裡，
    /// 不在 <see cref="ImplicitSetter"/> 看得到的字串 setter 裡。基底讀不出來也算「可能」。
    /// </summary>
    public bool ImplicitStyleMaySetTemplate(XElement from, string targetType)
    {
        var file = FileOf(from);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        bool Walk(StyleRecord r, int depth)
        {
            if (depth > 16 || !seen.Add(r.Origin ?? (object)r)) return false;
            if (r.SetsTemplate || r.BasedOnUnreadable) return true;
            if (r.BasedOnKey is not null)
                return StylesByKey(r.Origin, r.BasedOnKey, r.Origin is null ? r.File : file) is not { } bases
                       || bases.Any(b => Walk(b, depth + 1));
            if (r.BasedOnType is not null)
                return ImplicitStyles(r.Origin, r.BasedOnType, file, self: r).Any(b => Walk(b, depth + 1));
            return false;
        }
        return ImplicitStyles(from, targetType, file).Any(r => Walk(r, 0));
    }

    /// <summary>專案裡有沒有針對這個型別的隱含樣式（從這個元素的位置看得到的）。</summary>
    public bool HasImplicitStyle(XElement from, string targetType) =>
        FindLexicalImplicit(from, targetType) is not null || _implicit.ContainsKey(targetType);

    // ───────────────────────── 屬性解析 ─────────────────────────

    /// <summary>向下相容的簡化版：只要確定的值，其餘一律 null。**新程式碼請用 <see cref="ResolveEx"/>。**</summary>
    public string? Resolve(XElement element, string property, bool inheritable) =>
        ResolveEx(element, property, inheritable) is { Kind: ResolveKind.Value } r ? r.Value : null;

    /// <summary>
    /// 元素身上這個屬性的生效值，依 WPF 的優先序：
    /// 本地屬性 &gt; 明寫的樣式（含 BasedOn 鏈）&gt; 隱含樣式 &gt; 繼承自祖先。
    /// </summary>
    public Resolved ResolveEx(XElement element, string property, bool inheritable)
    {
        // ⚠ 坑 175（資安稽核 F39）：屬性名可能來自 repo（{TemplateBinding 1x}、{TemplateBinding a:b}），
        //   不是合法的 XML 名字時直接當 XName 用會丟 XmlException，整支工具當掉、不出報告。量不到，不是當掉
        if (AttributeNameOf(property) is not { } name)
            return Resolved.Unknown($"'{property}' is not a property name this tool can read");

        var file = FileOf(element);
        var setterName = PropertyName.Normalize(property);
        var propertyElement = "." + property;

        for (var cur = element; cur is not null; cur = inheritable ? cur.Parent : null)
        {
            // 屬性元素（<Grid.Children>）不是物件，沒有屬性也沒有樣式
            if (cur.Name.LocalName.Contains('.', StringComparison.Ordinal))
            {
                // ⚠ 快顯的字型不從擁有者繼承。WPF 實測（視窗 Courier New 30）：Button 的 ToolTip、ContextMenu
                //   與裡面的 MenuItem 都是系統字型 12（這台繁中 Windows 是 Microsoft JhengHei UI）——
                //   預設樣式用 SystemFonts.StatusFont／MenuFont 設了字型，樣式贏過繼承。
                //   所以走到 <X.ToolTip>／<X.ContextMenu> 就停：沒人設定就是預設字型，不是視窗的。
                //   直接放在 <X.ToolTip> 裡的內容由 WPF 包進一個隱含的 ToolTip，它的隱含樣式也算
                var isTip = cur.Name.LocalName.EndsWith(".ToolTip", StringComparison.Ordinal);
                var isMenu = cur.Name.LocalName.EndsWith(".ContextMenu", StringComparison.Ordinal);
                if (inheritable && (isTip || isMenu) && setterName.StartsWith("Font", StringComparison.Ordinal))
                    return isTip ? ImplicitSetter(cur, "ToolTip", property) : Resolved.NotSet;
                continue;
            }

            // 1. 本地屬性
            if (LocalAttribute(cur, property, name) is { } raw)
                return ValueOf(raw, cur, file);

            // 屬性元素寫法（<Border.Padding>…）：有人設定了，但值是物件
            // ⚠ 資安稽核 F34：以前每一層都把所有子元素掃一遍、每個還組一個字串 —— 兩萬個兄弟放在同一個面板裡，
            //   每個位置的每個字型屬性都要掃兩萬次。大元素的子元素現在有索引（XmlLookup）
            if (XmlLookup.FirstChild(cur, cur.Name.LocalName + propertyElement) is not null)
                return Resolved.Unknown("set through a property element");

            // 2. 明寫的樣式。⚠ WPF 裡明寫的 Style 會**整個取代**隱含樣式（除非它自己 BasedOn），
            //    所以有明寫樣式時不再查隱含樣式。
            var (hasExplicit, fromExplicit) = FromExplicitStyle(cur, setterName, file);
            if (hasExplicit)
            {
                if (fromExplicit.Kind != ResolveKind.NotSet) return fromExplicit;
                continue;
            }

            // 3. 隱含樣式（TargetType 完全相同才套用）
            var r = FromStyles(ImplicitFor(cur, file), setterName, file);
            if (r.Kind != ResolveKind.NotSet) return r;
        }

        return inheritable && InheritedFromHost is { } host ? host(element, property) : Resolved.NotSet;
    }

    private (bool HasExplicit, Resolved Result) FromExplicitStyle(XElement el, string setterName, string file)
    {
        var local = el.Name.LocalName;

        var raw = XmlLookup.Attribute(el, StyleAttribute)?.Value;
        if (raw is not null)
        {
            var key = ResourceKeyOf(raw);
            if (key is null) return (true, Resolved.Unknown($"<{local}> has a Style this tool cannot read"));
            if (StylesByKey(el, key, file) is not { } candidates)
                return (true, Resolved.Unknown($"<{local}> is styled by '{key}', which is not defined in the project"));
            return (true, FromStyles(candidates, setterName, file));
        }

        // 行內樣式：<Button.Style><Style …/></Button.Style>
        if (InlineStyle(el) is { } inline)
            return (true, FromStyles([Lexical(inline, file)], setterName, file));

        return (false, Resolved.NotSet);
    }

    private static XElement? InlineStyle(XElement el) =>
        XmlLookup.FirstChild(el, el.Name.LocalName + ".Style") is { } holder ? XmlLookup.FirstChild(holder, "Style") : null;

    private static readonly XName StyleAttribute = "Style";
    private static readonly XName TemplateAttribute = "Template";

    /// <summary>
    /// 幾個候選樣式（同名的多份定義）各自沿 BasedOn 往上找，答案一致才採用（<see cref="Agree"/>）。
    /// 每個候選都從空的路徑開始，所以共用一次 <see cref="ChainWalk{T}"/>（記住的答案、步數上限）。
    /// </summary>
    private Resolved FromStyles(List<StyleRecord> candidates, string setterName, string file)
    {
        if (candidates.Count == 0) return Resolved.NotSet;
        var walk = new ChainWalk<Resolved>();
        var result = Agree(candidates, s => FromRecord(s, setterName, file, 0, walk).Result);
        return walk.Exhausted ? Resolved.Unknown(ChainWalk<Resolved>.TooManyPaths) : result;
    }

    /// <summary>
    /// 沿 BasedOn 往上找。
    ///
    /// ⚠ **要記錄走過的樣式，不能只靠深度上限。** 第一版只擋深度 16：
    ///   <c>BasedOn="{StaticResource {x:Type Button}}"</c> 的隱含樣式在專案裡有 N 份時，
    ///   每一份都把其他 N−1 份當基底，查找是 N 的 16 次方 —— 實跑 MaterialDesign 直接卡死。
    ///
    /// ⚠ **也要記住算過的答案**（資安稽核 F9）：同一個鍵定義 k 份、一層接一層 BasedOn，每條路徑各走一次的話是
    ///   k 的層數次方 —— 幾十行樣式就讓 CI 卡到逾時。記法與為什麼跟舊的逐條路徑走法答案一模一樣，見 <see cref="ChainWalk{T}"/>。
    /// </summary>
    /// <returns>Consulted：有沒有問過「這個樣式在不在路徑上」（深度超過上限的沒問）；Below：底下問過的樣式。</returns>
    private (Resolved Result, bool Consulted, HashSet<object>? Below) FromRecord(StyleRecord r, string setterName, string file, int depth, ChainWalk<Resolved> walk)
    {
        if (walk.Exhausted || depth > ChainWalk<Resolved>.MaxDepth) return (Resolved.NotSet, false, null);
        var id = r.Origin ?? (object)r;
        if (walk.OnPath(id)) return (Resolved.NotSet, true, null);

        if (r.Setters.TryGetValue(setterName, out var raw)) return (ValueOf(raw, r.Origin, r.Origin is null ? r.File : file), true, null);

        if (r.BasedOnUnreadable) return (Resolved.Unknown("a style in the chain has a BasedOn this tool cannot read"), true, null);

        // 記住的答案只有展開過基底的樣式才有（上面幾種情形都不展開），所以可以先查，省掉找基底
        if (walk.Recall(r, depth) is { } known) return (known.Result, true, known.Below);

        List<StyleRecord> bases;
        if (r.BasedOnKey is not null)
        {
            // 基底樣式在專案外 → 它設了什麼我們看不到
            if (StylesByKey(r.Origin, r.BasedOnKey, r.Origin is null ? r.File : file) is not { } byKey)
                return (Resolved.Unknown($"based on '{r.BasedOnKey}', which is not defined in the project"), true, null);
            bases = byKey;
        }
        else if (r.BasedOnType is not null)
            bases = ImplicitStyles(r.Origin, r.BasedOnType, file, self: r);
        else
            return (Resolved.NotSet, true, null);

        if (!walk.Enter(id)) return (Resolved.NotSet, false, null);

        var below = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var result = Agree(bases, b =>
        {
            var (value, consulted, deeper) = FromRecord(b, setterName, file, depth + 1, walk);
            if (consulted) below.Add(b.Origin ?? (object)b);
            if (deeper is not null) below.UnionWith(deeper);
            return value;
        });

        walk.Leave(id);
        walk.Remember(r, depth, result, below);
        return (result, true, below);
    }

    /// <summary>
    /// 應用程式層級的隱含樣式寫 <c>BasedOn="{StaticResource {x:Type Button}}"</c>：
    /// 以「在它之前合併進來的那個 Button 隱含樣式」為基底，沒有的話就是佈景的預設樣式。
    ///
    /// 靜態不知道合併的順序，所以把基底限定成**自己不是以型別為基底**的那些定義：
    ///   - 實查 Playnite：DefaultControls/Button.xaml 定義真正的樣式，另一個檔案的隱含樣式
    ///     以型別為基底、只加了觸發器 → 後者的基底是前者。
    ///   - N 個佈景檔各有一份、全部都以型別為基底：它們是同一個位置的不同版本，
    ///     彼此不是基底 → 基底是佈景的預設樣式。
    ///
    /// ⚠ 不加這個限制的話，N 份互相把對方當基底，路徑數是 N 的階乘 —— 測試用 12 份就跑不完，
    ///   「記錄走過的樣式」也擋不住（每條路徑各自都沒有重複）。實跑 MaterialDesign 直接卡死。
    /// </summary>
    private static bool BasesItselfOnItsType(StyleRecord r) =>
        r.Origin is null && r.Key is null && r.BasedOnType is not null && r.BasedOnType == r.TargetType;

    /// <summary>
    /// 一次 BasedOn 查找（<see cref="FromRecord"/>、<see cref="TemplateInChain"/>）的路徑、記住的答案與步數上限。
    ///
    /// 舊的寫法：每個候選各帶一份「這條路徑上走過的樣式」的複本往下走，走到路徑上已有的樣式就當成「這條路沒人設定」。
    /// 答案只取決於 (樣式, 深度, 路徑上有哪些樣式)。這裡改成一份路徑（進去加、出來減，跟各帶複本等價），
    /// 並且記住每個 (樣式, 深度) 算出來的答案。
    ///
    /// ⚠ 記住的答案**不能直接拿來用**：同一個樣式從不同路徑走到，路徑上的樣式不同，底下被環切斷的地方就可能不同。
    ///   所以同時記下「底下問過哪些樣式在不在路徑上」（Below，深度超過上限的沒問、不算），以及當時那些樣式裡
    ///   有哪幾個在路徑上。之後只有在「Below 裡在路徑上的，恰好是同一批」時才重用 —— 那時底下每一次
    ///   「在不在路徑上」的判斷都跟當時一樣，整個走法逐步相同，答案也就一樣。沒有環的鏈（F9、F23 的情形），
    ///   Below 跟目前的路徑沒有交集，每個 (樣式, 深度) 只算一次。
    ///
    /// ⚠ 互為基底的重複定義（K0 有 k 份以 K1 為基底、K1 有 k 份以 K0 為基底）：每條路徑走過的樣式都不同，記住也沒用，
    ///   路徑數是 k 的階乘級。這種只能設上限：一次查找超過 <see cref="MaxSteps"/> 步就放棄，答案是**不知道**
    ///   （不是「沒設定」，不會變成預設值）。真實專案的一次查找是個位數到幾十步（語料實跑見 PR 說明）。
    /// </summary>
    private sealed class ChainWalk<T>
    {
        /// <summary>BasedOn 鏈的深度上限（舊版就有）：超過的那一層當成沒人設定（範本查找則是不知道）。</summary>
        public const int MaxDepth = 16;

        /// <summary>
        /// 一次查找最多展開幾個樣式的基底（記住的答案不算）。語料 55 個專案實跑（2026-12-25）最多的一次是 32 步；
        /// 上限是它的三十倍。超過的只有互為基底、又各有很多份重複定義的樣式（每多一份，路徑數乘上份數）。
        /// </summary>
        public const int MaxSteps = 1_000;

        public const string TooManyPaths =
            "the BasedOn chains of the styles with this key or target branch into too many combinations to follow (duplicated definitions)";

        private readonly HashSet<object> _path = new(ReferenceEqualityComparer.Instance);
        private Dictionary<(StyleRecord, int), List<Group>>? _memo;
        private int _steps;

        public bool Exhausted { get; private set; }

        /// <summary>
        /// 同一個 (樣式, 深度) 底下問過同一批樣式（Below）的答案，用「其中哪幾個在路徑上」查。
        /// 同一個鍵通常只有一兩種 Below（底下會走到的樣式），但路徑可以有很多種 —— 所以分組，組內用雜湊查，
        /// 不要每次都把所有記住的答案逐一比對（互為基底的重複定義裡，那會讓每一步都越來越慢）。
        /// </summary>
        private sealed class Group(HashSet<object> below)
        {
            public HashSet<object> Below { get; } = below;
            public Dictionary<PathKey, T> Results { get; } = [];
        }

        /// <summary>一組樣式（順序不重要）。相等就是集合相等。</summary>
        private readonly struct PathKey(object[] ids) : IEquatable<PathKey>
        {
            private readonly object[] _ids = ids;
            private readonly int _hash = HashOf(ids);

            private static int HashOf(object[] ids)
            {
                var h = ids.Length;
                foreach (var id in ids) h = unchecked(h + (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(id) * 16777619));
                return h;
            }

            public bool Equals(PathKey other)
            {
                if (_hash != other._hash || _ids.Length != other._ids.Length) return false;
                foreach (var id in _ids)
                    if (Array.IndexOf(other._ids, id) < 0) return false;
                return true;
            }

            public override bool Equals(object? obj) => obj is PathKey k && Equals(k);
            public override int GetHashCode() => _hash;
        }

        public bool OnPath(object id) => _path.Contains(id);

        /// <summary>展開一個樣式的基底：放上路徑。步數用完回 false（之後的每一步都直接放棄）。</summary>
        public bool Enter(object id)
        {
            if (++_steps > MaxSteps)
            {
                Exhausted = true;
                return false;
            }
            _path.Add(id);
            return true;
        }

        public void Leave(object id) => _path.Remove(id);

        public (T Result, HashSet<object> Below)? Recall(StyleRecord r, int depth)
        {
            if (_memo is null || !_memo.TryGetValue((r, depth), out var groups)) return null;
            foreach (var g in groups)
                if (g.Results.TryGetValue(OnPathWithin(g.Below), out var result)) return (result, g.Below);
            return null;
        }

        public void Remember(StyleRecord r, int depth, T result, HashSet<object> below)
        {
            if (Exhausted) return;
            _memo ??= [];
            if (!_memo.TryGetValue((r, depth), out var groups)) _memo[(r, depth)] = groups = [];
            var group = groups.Find(g => g.Below.SetEquals(below));
            if (group is null) groups.Add(group = new Group(below));
            group.Results[OnPathWithin(group.Below)] = result;
        }

        /// <summary>目前路徑上、屬於 <paramref name="below"/> 的那幾個樣式。</summary>
        private PathKey OnPathWithin(HashSet<object> below) => new([.. _path.Where(below.Contains)]);
    }

    /// <summary>把屬性的原始寫法變成值：字面值直接用，資源引用去查，其他標記延伸是讀不出來。</summary>
    /// <param name="from">資源引用從哪個元素的位置開始找（null = 只看全域）。</param>
    private Resolved ValueOf(string raw, XElement? from, string file)
    {
        var t = raw.Trim();
        if (t.Length == 0) return Resolved.NotSet;
        if (t.StartsWith("{}", StringComparison.Ordinal)) return Resolved.Of(t[2..]);
        if (!t.StartsWith('{')) return Resolved.Of(t);

        if (t.Equals("{x:Null}", StringComparison.Ordinal)) return Resolved.NotSet;

        if (SystemScrollBarWidth is { } scrollBar && t.Contains("SystemParameters.VerticalScrollBarWidth", StringComparison.Ordinal))
            return Resolved.Of(scrollBar.ToString("R", System.Globalization.CultureInfo.InvariantCulture));

        if (ResourceKeyOf(t) is { } key)
        {
            if (from is not null && FindLexical(from, key) is { } lexical)
                return ValueOfResource(lexical) is { } v ? Resolved.Of(v)
                    : lexical.Name.LocalName == "DataTemplate" ? Resolved.Of(TokenOf(lexical))
                    : Resolved.Unknown($"resource '{key}' is not a plain value");

            if (_dataTemplates.TryGetValue(key, out var templates) && !_values.ContainsKey(key))
            {
                var found = SameFileFirst(templates, x => x.File, file);
                return found.Count == 1 ? Resolved.Of(TokenOf(found[0].Template))
                    : Resolved.Unknown($"DataTemplate '{key}' is defined in {found.Count} places");
            }

            if (!_values.TryGetValue(key, out var all))
                return Resolved.Unknown($"resource '{key}' has no readable value in the project");

            var candidates = SameFileFirst(all, v => v.File, file);
            var first = candidates[0].Value;
            return candidates.All(c => c.Value == first)
                ? Resolved.Of(first)
                : Resolved.Unknown($"resource '{key}' is defined with different values in {candidates.Count} places");
        }

        return Resolved.Unknown("set by a binding or markup extension");
    }

    /// <summary>多個候選時，**答案一致才採用**。不一致就是不知道 —— 不要隨便挑一個。</summary>
    private static Resolved Agree(List<StyleRecord> candidates, Func<StyleRecord, Resolved> pick)
    {
        if (candidates.Count == 0) return Resolved.NotSet;
        var first = pick(candidates[0]);
        for (var i = 1; i < candidates.Count; i++)
        {
            var other = pick(candidates[i]);
            if (other.Kind != first.Kind || other.Value != first.Value)
                return Resolved.Unknown($"defined differently in {candidates.Count} styles with the same key or target");
        }
        return first;
    }

    // ───────────────────────── 範本 ─────────────────────────

    /// <summary>
    /// 這個元素用的是哪個控制項範本。內距表量的是預設範本；換掉之後表裡的數字不適用 ——
    /// 拿得到新範本就從它算（<see cref="TemplateKind.Custom"/>），拿不到就是不知道。
    /// </summary>
    public TemplateInfo TemplateOf(XElement element)
    {
        var local = element.Name.LocalName;
        var file = FileOf(element);

        // 1. 本地
        if (XmlLookup.Attribute(element, TemplateAttribute)?.Value is { } rawTemplate)
        {
            if (ResourceKeyOf(rawTemplate) is { } key && FindTemplate(element, key, file) is { } keyed)
                return TemplateInfo.Custom(keyed, $"Template '{key}'");
            return TemplateInfo.Unknown("has a Template this tool cannot read");
        }

        if (XmlLookup.FirstChild(element, local + ".Template") is { } holder)
            return XmlLookup.FirstChild(holder, "ControlTemplate") is { } own
                ? TemplateInfo.Custom(own, "its own ControlTemplate")
                : TemplateInfo.Unknown("has a Template this tool cannot read");

        // 2. 明寫的樣式
        var styleRaw = XmlLookup.Attribute(element, StyleAttribute)?.Value;
        if (styleRaw is not null)
        {
            var key = ResourceKeyOf(styleRaw);
            if (key is null) return TemplateInfo.Unknown("has a Style this tool cannot read");
            if (StylesByKey(element, key, file) is not { } candidates)
                return TemplateInfo.Unknown($"is styled by '{key}', which is not defined in the project");
            return TemplateFrom(candidates, file, $"style '{key}'");
        }

        if (InlineStyle(element) is { } inline)
            return TemplateFrom([Lexical(inline, file)], file, "its inline Style");

        // 3. 隱含樣式
        return TemplateFrom(ImplicitFor(element, file), file, $"the implicit Style for {local}");
    }

    private TemplateInfo TemplateFrom(List<StyleRecord> candidates, string file, string what)
    {
        if (candidates.Count == 0) return TemplateInfo.Default;

        // 每個候選都從空的路徑開始：共用一次查找（記住的答案、步數上限），理由見 ChainWalk
        var walk = new ChainWalk<TemplateInfo>();
        var results = candidates.Select(c => TemplateInChain(c, file, what, 0, walk).Result).ToList();
        return walk.Exhausted
            ? TemplateInfo.Unknown($"{what}: {ChainWalk<TemplateInfo>.TooManyPaths}")
            : Combine(results, what);
    }

    /// <summary>同名的多個定義（各檔一份）合成一個答案：有任何一份看不到就是不知道；
    /// 否則把全部候選交給呼叫端，由它確認算出來的內距一不一致。</summary>
    private static TemplateInfo Combine(List<TemplateInfo> results, string what)
    {
        if (results.Count == 1) return results[0];
        if (results.FirstOrDefault(r => r.Kind == TemplateKind.Unknown) is { Kind: TemplateKind.Unknown } unknown) return unknown;
        if (results.Any(r => r.Kind == TemplateKind.Theme))
            return results.All(r => r.Kind == TemplateKind.Theme && r.Theme == results[0].Theme)
                ? results[0]
                : TemplateInfo.Unknown($"{what} is defined in {results.Count} places, not all on the same theme style");
        if (results.All(r => r.Kind == TemplateKind.Default)) return TemplateInfo.Default;

        // 展開巢狀的候選（基底樣式自己也有好幾份時）
        var alternatives = new List<XElement?>();
        foreach (var r in results)
        {
            if (r.Alternatives is { } nested) alternatives.AddRange(nested);
            else alternatives.Add(r.Template);
        }

        var distinct = alternatives.Distinct(ReferenceEqualityComparer.Instance).Cast<XElement?>().ToList();
        if (distinct.Count == 1) return results.First(r => r.Kind == TemplateKind.Custom);

        var first = results.First(r => r.Kind == TemplateKind.Custom);
        return new TemplateInfo(TemplateKind.Custom, first.Template, $"{what} (defined in {results.Count} places)")
        {
            Alternatives = distinct,
        };
    }

    /// <summary>
    /// 沿 BasedOn 找換掉範本的樣式。跟 <see cref="FromRecord"/> 同一種走法（資安稽核 F23：同名的多份定義一層接一層時，
    /// 不記住答案就是份數的層數次方，而且 <see cref="Combine"/> 每一層都把候選串成更長的清單）。
    /// </summary>
    /// <returns>Consulted 與 Below 的意思見 <see cref="FromRecord"/>。</returns>
    private (TemplateInfo Result, bool Consulted, HashSet<object>? Below) TemplateInChain(StyleRecord r, string file, string what, int depth, ChainWalk<TemplateInfo> walk)
    {
        if (walk.Exhausted) return (TemplateInfo.Default, false, null);
        if (depth > ChainWalk<TemplateInfo>.MaxDepth) return (TemplateInfo.Unknown($"{what} has a BasedOn chain that is too deep"), false, null);
        var id = r.Origin ?? (object)r;
        if (walk.OnPath(id)) return (TemplateInfo.Default, true, null);   // 繞回來了：這條路上沒有人換範本

        if (r.Theme is { } theme) return (TemplateInfo.FromTheme(theme, r.Key is { } k ? $"the theme's style '{k}'" : $"the theme's {theme.TargetType} style"), true, null);

        if (r.SetsTemplate)
        {
            if (r.Template is not null) return (TemplateInfo.Custom(r.Template, what), true, null);
            if (r.TemplateKey is not null && FindTemplate(r.Origin, r.TemplateKey, r.Origin is null ? r.File : file) is { } keyed)
                return (TemplateInfo.Custom(keyed, what), true, null);
            return (TemplateInfo.Unknown($"{what} replaces the ControlTemplate with one this tool cannot read"), true, null);
        }

        if (r.BasedOnUnreadable) return (TemplateInfo.Unknown($"{what} has a BasedOn this tool cannot read"), true, null);

        // 記住的答案只有展開過基底的樣式才有，所以可以先查，省掉找基底
        if (walk.Recall(r, depth) is { } known) return (known.Result, true, known.Below);

        List<StyleRecord> bases;
        if (r.BasedOnKey is not null)
        {
            if (StylesByKey(r.Origin, r.BasedOnKey, r.Origin is null ? r.File : file) is not { } byKey)
                return (TemplateInfo.Unknown($"{what} is based on '{r.BasedOnKey}', which is not defined in the project"), true, null);
            bases = byKey;
        }
        else if (r.BasedOnType is not null)
            bases = ImplicitStyles(r.Origin, r.BasedOnType, file, self: r);
        else
            return (TemplateInfo.Default, true, null);

        if (bases.Count == 0) return (TemplateInfo.Default, true, null);

        if (!walk.Enter(id)) return (TemplateInfo.Default, false, null);

        var below = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var results = new List<TemplateInfo>(bases.Count);
        foreach (var b in bases)
        {
            var (info, consulted, deeper) = TemplateInChain(b, file, what, depth + 1, walk);
            if (consulted) below.Add(b.Origin ?? (object)b);
            if (deeper is not null) below.UnionWith(deeper);
            results.Add(info);
        }
        var result = Combine(results, what);

        walk.Leave(id);
        walk.Remember(r, depth, result, below);
        return (result, true, below);
    }

    private string TokenOf(XElement template)
    {
        if (!_dataTemplateIds.TryGetValue(template, out var id))
        {
            id = _dataTemplateById.Count;
            _dataTemplateById.Add(template);
            _dataTemplateIds[template] = id;
        }
        return DataTemplateToken + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 元素的 <paramref name="property"/>（ContentTemplate、HeaderTemplate）生效的 DataTemplate。
    /// 沒設定：(NotSet, null)。設了、而且找得到唯一的那個範本：(Value, 範本)。
    /// 設了但讀不出來（綁定、Selector 之外的寫法、同名定義好幾份）：(Unreadable, null)，Why 說明原因。
    /// 本地的屬性元素（&lt;Button.ContentTemplate&gt;&lt;DataTemplate&gt;…）也認。
    /// </summary>
    public (Resolved Result, XElement? Template) DataTemplateOf(XElement element, string property)
    {
        var holder = XmlLookup.FirstChild(element, element.Name.LocalName + "." + property);
        if (holder is not null)
        {
            var inline = holder.Elements().ToList();
            return inline is [{ Name.LocalName: "DataTemplate" } only]
                ? (Resolved.Of(TokenOf(only)), only)
                : (Resolved.Unknown($"{property} is set to something other than a DataTemplate"), null);
        }

        var r = ResolveEx(element, property, inheritable: false);
        if (!r.IsValue) return (r, null);
        if (r.Value!.StartsWith(DataTemplateToken, StringComparison.Ordinal)
            && int.TryParse(r.Value.AsSpan(DataTemplateToken.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id)
            && id < _dataTemplateById.Count)
            return (r, _dataTemplateById[id]);
        return (Resolved.Unknown($"{property}=\"{r.Value}\" is not a DataTemplate this tool can find"), null);
    }

    private XElement? FindTemplate(XElement? from, string key, string file)
    {
        if (from is not null && FindLexical(from, key) is { } lexical)
            return lexical.Name.LocalName == "ControlTemplate" ? lexical : null;

        if (!_templates.TryGetValue(key, out var all)) return null;
        var candidates = SameFileFirst(all, t => t.File, file);
        return candidates.Count == 1 ? candidates[0].Template : null;
    }

    // ───────────────────────── 小工具 ─────────────────────────

    /// <summary>本地屬性。字型屬性另外認 TextElement.X／TextBlock.X／Control.X 這種附加寫法 ——
    /// `&lt;StackPanel TextElement.FontSize="14"&gt;` 是常見的設定繼承值的方式。
    /// 帶擁有者的查詢（IconElement.Width）另外認帶前綴的寫法（hc:IconElement.Width）。</summary>
    private static string? LocalAttribute(XElement el, string property, XName name)
    {
        if (XmlLookup.Attribute(el, name)?.Value is { } direct && !string.IsNullOrWhiteSpace(direct)) return direct;

        if (property.Contains('.', StringComparison.Ordinal)
            && XmlLookup.FirstAttributeNamed(el, property)?.Value is { } prefixed && !string.IsNullOrWhiteSpace(prefixed))
            return prefixed;

        if (AttachedFontNames.TryGetValue(property, out var attachedNames))
        {
            foreach (var attachedName in attachedNames)
                if (XmlLookup.Attribute(el, attachedName)?.Value is { } attached && !string.IsNullOrWhiteSpace(attached))
                    return attached;
        }

        return null;
    }

    /// <summary>字型屬性的附加寫法（TextElement.X、TextBlock.X、Control.X，依序）。先建好，不用每一層每個屬性都組字串。</summary>
    private static readonly Dictionary<string, XName[]> AttachedFontNames = FontProperties.ToDictionary(
        p => p, p => new[] { "TextElement.", "TextBlock.", "Control." }.Select(owner => XName.Get(owner + p)).ToArray(), StringComparer.Ordinal);

    /// <summary>
    /// 屬性名當成 XName 的樣子；不是合法的名字（數字開頭、帶冒號…）回 null。
    /// 跟以前的 <c>el.Attribute(string)</c> 用同一個轉換，所以以前查得到的名字，查法完全不變。
    /// </summary>
    private static XName? AttributeNameOf(string property)
    {
        try { return property; }
        catch (System.Xml.XmlException) { return null; }
        catch (ArgumentException) { return null; }
    }

    private static string FileOf(XElement element) =>
        element.Document?.Annotation<SourceFile>()?.Path ?? "";

    /// <summary>{StaticResource K} / {DynamicResource K} / {ThemeResource K} 的 K。其他寫法回 null。</summary>
    internal static string? ResourceKeyOf(string? markup)
    {
        if (string.IsNullOrWhiteSpace(markup)) return null;
        var t = markup.Trim();
        if (!t.StartsWith('{') || !t.EndsWith('}')) return null;
        var inner = t[1..^1].Trim();
        foreach (var prefix in (ReadOnlySpan<string>)["StaticResource", "DynamicResource", "ThemeResource"])
        {
            if (!inner.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = inner[prefix.Length..].Trim();
            if (rest.StartsWith("ResourceKey=", StringComparison.Ordinal)) rest = rest["ResourceKey=".Length..].Trim();
            if (rest.Length == 0 || rest.StartsWith('{')) return null;   // {StaticResource {x:Type …}} 之類
            var end = rest.IndexOfAny([' ', ',']);
            return end < 0 ? rest : rest[..end];
        }
        return null;
    }

    /// <summary>TargetType="{x:Type Button}" 與 TargetType="Button" 是同一件事。</summary>
    internal static string? NormalizeType(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        if (t.StartsWith('{'))
        {
            if (!t.EndsWith('}')) return null;
            var inner = t[1..^1].Trim();
            if (!inner.StartsWith("x:Type", StringComparison.Ordinal)) return null;
            t = inner["x:Type".Length..].Trim();
        }
        var colon = t.LastIndexOf(':');
        return colon >= 0 ? t[(colon + 1)..] : t;
    }
}

/// <summary>
/// 掛在元素（或文件）上、只描述它**自己的屬性**與**直接子節點**的快取。
///
/// ⚠ 文件在掃描途中會被改：TryToolTipSite 暫時掛一個 &lt;X.ToolTip&gt; 再拿掉，改寫（別名、GridPanel、Avalonia、WinUI）
///   改名字與屬性。所以每個快取都聽 Changing／Changed 事件：發送者是它自己的屬性、它的直接子節點（加入時在 Changed
///   看得到父元素，移除時在 Changing 看得到），或它自己（改名字）時就作廢，下次查的時候重建。更深的節點改了不影響。
///   LINQ to XML 的變更事件會一路往上傳，所以子孫的改動也會叫到這裡，只是不作廢。
/// </summary>
internal abstract class ShallowCache
{
    protected XContainer Owner { get; }

    /// <summary>它自己的屬性（或名字）改過了。</summary>
    protected bool AttributesStale { get; set; } = true;

    /// <summary>它的直接子節點（或子元素的名字、註解與文字的內容）改過了。</summary>
    protected bool ChildrenStale { get; set; } = true;

    protected ShallowCache(XContainer owner)
    {
        Owner = owner;
        owner.Changing += OnChange;
        owner.Changed += OnChange;
        owner.AddAnnotation(this);
    }

    private void OnChange(object? sender, XObjectChangeEventArgs e)
    {
        if (ReferenceEquals(sender, Owner))
        {
            AttributesStale = ChildrenStale = true;
            return;
        }
        if (sender is XAttribute a)
        {
            if (ReferenceEquals(a.Parent, Owner)) AttributesStale = true;
            return;
        }
        if (sender is XNode n && (ReferenceEquals(n.Parent, Owner) || (n.Parent is null && ReferenceEquals(n.Document, Owner))))
            ChildrenStale = true;
    }
}

/// <summary>
/// 大元素的屬性與子元素查找（資安稽核 F34、F49）。
///
/// LINQ to XML 的 <c>XElement.Attribute(name)</c> 與「第一個叫這個名字的子元素」都是從頭掃。根元素有十萬個屬性、
/// 或一個面板裡有兩萬個子元素時，每個文字位置往上找字型的每一步都要掃一遍：位置數乘以大小，再乘以七個字型屬性。
/// 小元素照舊直接掃；掃到第 <see cref="Small"/> 個還沒結束，才建一次索引掛在元素上（<see cref="ShallowCache"/>，改了會作廢）。
///
/// 答案永遠跟直接掃一樣：同一個名字取第一個（屬性的 XName 本來就不會重複）。
/// </summary>
internal static class XmlLookup
{
    /// <summary>小於這個數的屬性或子節點，直接掃比查索引快。</summary>
    internal const int Small = 32;

    /// <summary>= <c>el.Attribute(name)</c>。</summary>
    public static XAttribute? Attribute(XElement el, XName name)
    {
        if (el.Annotation<Index>() is { } index) return index.Attribute(name);
        var n = 0;
        for (var a = el.FirstAttribute; a is not null; a = a.NextAttribute)
        {
            if (a.Name == name) return a;
            if (++n == Small) return new Index(el).Attribute(name);
        }
        return null;
    }

    /// <summary>= <c>el.Attributes().FirstOrDefault(a =&gt; a.Name.LocalName == localName)</c>（不管命名空間，hc:IconElement.Width）。</summary>
    public static XAttribute? FirstAttributeNamed(XElement el, string localName)
    {
        if (el.Annotation<Index>() is { } index) return index.FirstAttributeNamed(localName);
        var n = 0;
        for (var a = el.FirstAttribute; a is not null; a = a.NextAttribute)
        {
            if (a.Name.LocalName == localName) return a;
            if (++n == Small) return new Index(el).FirstAttributeNamed(localName);
        }
        return null;
    }

    /// <summary>= <c>el.Elements().FirstOrDefault(e =&gt; e.Name.LocalName == localName)</c>。</summary>
    public static XElement? FirstChild(XElement el, string localName)
    {
        if (el.IsEmpty) return null;
        if (el.Annotation<Index>() is { } index) return index.FirstChild(localName);
        var n = 0;
        for (var node = el.FirstNode; node is not null; node = node.NextNode)
        {
            if (node is XElement e && e.Name.LocalName == localName) return e;
            if (++n == Small) return new Index(el).FirstChild(localName);
        }
        return null;
    }

    private sealed class Index(XElement owner) : ShallowCache(owner)
    {
        private readonly Dictionary<XName, XAttribute> _attributes = [];
        private readonly Dictionary<string, XAttribute> _attributesByLocalName = new(StringComparer.Ordinal);
        private readonly Dictionary<string, XElement> _children = new(StringComparer.Ordinal);

        public XAttribute? Attribute(XName name)
        {
            RefreshAttributes();
            return _attributes.GetValueOrDefault(name);
        }

        public XAttribute? FirstAttributeNamed(string localName)
        {
            RefreshAttributes();
            return _attributesByLocalName.GetValueOrDefault(localName);
        }

        public XElement? FirstChild(string localName)
        {
            if (ChildrenStale)
            {
                _children.Clear();
                foreach (var e in ((XElement)Owner).Elements()) _children.TryAdd(e.Name.LocalName, e);
                ChildrenStale = false;
            }
            return _children.GetValueOrDefault(localName);
        }

        private void RefreshAttributes()
        {
            if (!AttributesStale) return;
            _attributes.Clear();
            _attributesByLocalName.Clear();
            foreach (var a in ((XElement)Owner).Attributes())
            {
                _attributes.TryAdd(a.Name, a);
                _attributesByLocalName.TryAdd(a.Name.LocalName, a);
            }
            AttributesStale = false;
        }
    }
}
