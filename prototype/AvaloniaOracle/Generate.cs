// 產生 XamlFit 要內建的兩份 Avalonia 資料。都由這支量出來，不手抄主題 XAML（XamlA11y 坑 124：常數存在 ≠ 樣式用了它）。
//   --chrome-json <out>  Fluent 主題的控制項外框表，格式跟 src/XamlFit.Core/control-chrome.json 一樣（ChromeTable.Parse 讀得懂）
//   --dump-inter <dir>   Avalonia.Fonts.Inter 內嵌的那幾支 Inter（WithInterFont() 實際用的版本），給 `xamlfit fonts export` 用
using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform;
using Avalonia.VisualTree;

internal static class Generate
{
    private const double W = 100;   // 放進去的內容寬度

    public static int DumpInter(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var uri in AssetLoader.GetAssets(new Uri("avares://Avalonia.Fonts.Inter/Assets"), null))
        {
            using var s = AssetLoader.Open(uri);
            var path = Path.Combine(dir, Path.GetFileName(uri.AbsolutePath));
            using var f = File.Create(path);
            s.CopyTo(f);
            Console.WriteLine($"{path} {f.Length} bytes");
        }
        return 0;
    }

    private static Window Host(Control c)
    {
        var w = new Window { Width = 2000, Height = 2000, Content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { c } } };
        w.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return w;
    }

    private static Border Box() => new() { Width = W, Height = 10 };

    /// <summary>內容控制項：放一個 100 寬的方塊，量控制項多寬。</summary>
    private static double Around(Func<Control> make, Action<Control>? tweak = null)
    {
        var c = make();
        c.HorizontalAlignment = HorizontalAlignment.Left;
        tweak?.Invoke(c);
        var w = Host(c);
        var width = c.Bounds.Width - W;
        w.Close();
        return width;
    }

    /// <summary>文字框類：給控制項固定寬度，量裡面放內容的那一層剩多寬（內容寬不會往外撐，跟 WPF 那份的註記一樣）。</summary>
    private static double Host<THost>(Func<Control> make, Action<Control>? tweak = null) where THost : Control
    {
        var c = make();
        c.Width = 300;
        c.HorizontalAlignment = HorizontalAlignment.Left;
        tweak?.Invoke(c);
        var w = Host(c);
        var inner = c.GetVisualDescendants().OfType<THost>().FirstOrDefault();
        var width = inner is null ? double.NaN : 300 - inner.Bounds.Width;
        w.Close();
        return width;
    }

    private static double Sum(Thickness t) => t.Left + t.Right;

    public static int ChromeJson(string outPath)
    {
        var rows = new List<(string Name, double Chrome, double? Pad, double? Border, string? PadMode, string? BorderMode, double MinWidth, string? Note)>();

        void Content(string name, Func<Control> make, string? note = null)
        {
            var probe = make();
            var host = Host(probe);
            var pad = probe is TemplatedControl t ? Sum(t.Padding) : 0;
            var border = probe is TemplatedControl t2 ? Sum(t2.BorderThickness) : 0;
            var min = probe.MinWidth;
            host.Close();
            var chrome = Around(make);
            // 明寫 Padding=0／BorderThickness=0：少掉的正好是預設值 → replace；沒變 → ignore；其他 → 不寫（當成疊加，保守的那一邊）
            var noPad = Around(make, c => ((TemplatedControl)c).Padding = new Thickness(0));
            var noBorder = Around(make, c => ((TemplatedControl)c).BorderThickness = new Thickness(0));
            string? Mode(double without, double dflt) =>
                Math.Abs(chrome - without - dflt) < 0.01 ? "replace" : Math.Abs(chrome - without) < 0.01 ? "ignore" : null;
            rows.Add((name, chrome, pad, border, pad == 0 ? null : Mode(noPad, pad), border == 0 ? null : Mode(noBorder, border), min, note));
        }

        void Hosted<THost>(string name, Func<Control> make, string note) where THost : Control
        {
            var probe = make();
            var host = Host(probe);
            var pad = probe is TemplatedControl t ? Sum(t.Padding) : 0;
            var border = probe is TemplatedControl t2 ? Sum(t2.BorderThickness) : 0;
            var min = probe.MinWidth;
            host.Close();
            rows.Add((name, Host<THost>(make), pad, border, null, null, min, note));
        }

        Content("Button", () => new Button { Content = Box() });
        Content("ToggleButton", () => new ToggleButton { Content = Box() });
        Content("RepeatButton", () => new RepeatButton { Content = Box() });
        Content("HyperlinkButton", () => new HyperlinkButton { Content = Box() });
        Content("CheckBox", () => new CheckBox { Content = Box() });
        Content("RadioButton", () => new RadioButton { Content = Box() });
        Content("ToggleSwitch", () => new ToggleSwitch { Content = Box() }, "Content is the header above the switch; the switch itself is not in this width");
        Content("Label", () => new Label { Content = Box() });
        Content("ContentControl", () => new ContentControl { Content = Box() });
        Content("UserControl", () => new UserControl { Content = Box() });
        Content("ScrollViewer", () => new ScrollViewer { Content = Box() }, "the scroll bars are in scrollBarWidth (Fluent and Semi overlay the content, Simple takes space)");
        Content("ComboBoxItem", () => new ComboBoxItem { Content = Box() });
        Content("ListBoxItem", () => new ListBoxItem { Content = Box() });
        Content("TabItem", () => new TabItem { Header = Box() }, "Header width; the theme sets its own header FontSize (Fluent 24, Simple 16)");
        Content("MenuItem", () => new MenuItem { Header = Box() }, "a MenuItem outside a Menu (the popup-item template); top-level items in a Menu use another template");
        Content("Expander", () => new Expander { IsExpanded = true, Header = new Border { Width = 1, Height = 1 }, Content = Box() }, "content width (expanded); the header is in headers.Expander");
        Content("SplitButton", () => new SplitButton { Content = Box() });
        Content("DropDownButton", () => new DropDownButton { Content = Box() });
        Hosted<TextPresenter>("TextBox", () => new TextBox(), "measured via the templated text host (content width does not propagate)");
        Content("ComboBox", () => new ComboBox { ItemsSource = new object[] { Box() }, SelectedIndex = 0 }, "Avalonia sizes the box to the selected item (WPF does not); includes the drop-down glyph");

        // 標題：Expander 的標題列比標題內容多出多少
        var exp = new Expander { Header = Box(), HorizontalAlignment = HorizontalAlignment.Left };
        var ew = Host(exp);
        var expanderHeader = exp.Bounds.Width - W;
        ew.Close();

        // 視窗：headless 平台沒有外框，Window.Width 就是客戶區寬
        var win = new Window { Width = 500, Height = 300, Content = new Border() };
        win.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var windowFrame = 500 - ((Control)win.Content!).Bounds.Width;
        win.Close();

        // 捲軸：Fluent、Semi 的捲軸預設自動隱藏、疊在內容上，Simple 的佔位置 —— 量內容真的少了多少
        var inner = new Border { Height = 5000, HorizontalAlignment = HorizontalAlignment.Stretch };
        var sv = new ScrollViewer { Width = 300, Height = 200, Content = inner };
        var sw = Host(sv);
        var scrollBar = 300 - inner.Bounds.Width;
        sw.Close();

        // 字：主題用自己的字重畫的控制項（SemiTheme 的按鈕 600）。家族、字級不一樣或本地值蓋不過 → 這張表裝不下，不產生
        if (FontsProbe.Weights() is not { } weights) { Console.Error.WriteLine("--chrome-json: the theme draws text in a way the table cannot hold (see above)"); return 1; }

        var sb = new StringBuilder();
        sb.Append("{\n  \"schemaVersion\": 2,\n");
        sb.Append($"  \"generatedOn\": \"{DateTime.UtcNow:yyyy-MM-dd}\",\n");
        sb.Append($"  \"theme\": \"{ThemeLabel()}\",\n");
        sb.Append($"  \"dotnet\": \"{Environment.Version}\",\n");
        sb.Append($"  \"note\": \"Horizontal chrome in DIPs around the content of Avalonia's built-in controls under {OracleApp.ThemeName}. Generated by prototype/AvaloniaOracle --chrome-json (headless platform + Skia), not hand-copied. Same fields as control-chrome.json; the chrome widths do not depend on the font (checked with Inter, Segoe UI, DejaVu Sans and Helvetica).\",\n");
        sb.Append(Invariant($"  \"scrollBarWidth\": {scrollBar},\n"));
        sb.Append(scrollBar == 0
            ? $"  \"scrollBarWidthNote\": \"{OracleApp.ThemeName} scroll bars auto-hide and overlay the content, so the content keeps its width (measured: ScrollViewer 300 wide, content height 5000).\",\n"
            : $"  \"scrollBarWidthNote\": \"{OracleApp.ThemeName} scroll bars take space: the content loses this much (measured: ScrollViewer 300 wide, content height 5000).\",\n");
        sb.Append(Invariant($"  \"windowFrame\": {windowFrame},\n"));
        sb.Append("  \"windowFrameNote\": \"Avalonia's Window.Width is the client width (measured on the headless platform). Confirmed on a Windows desktop window with system decorations at 125%: ClientSize 500, content 500, FrameSize 514.4.\",\n");
        sb.Append(Invariant($"  \"windowFrameThreeD\": {windowFrame},\n"));
        sb.Append(Invariant($"  \"headers\": {{ \"Expander\": {expanderHeader} }},\n"));
        sb.Append("  \"headersNote\": \"Expander: header row width minus the header content (MinWidth 96 still applies to the whole control).\",\n");
        // 沒有控制項範本的元素：反射問的（不是 TemplatedControl 的 Control），不是憑印象列
        var candidates = new[] { "Grid", "StackPanel", "DockPanel", "WrapPanel", "Canvas", "UniformGrid", "RelativePanel", "Panel",
            "VirtualizingStackPanel", "Border", "Viewbox", "Decorator", "LayoutTransformControl", "ContentPresenter", "ItemsPresenter",
            "ScrollContentPresenter", "TextBlock", "SelectableTextBlock", "Image", "Rectangle", "Ellipse", "Path", "Line", "Polygon",
            "Run", "Span", "Bold", "Italic", "Underline", "LineBreak", "InlineUIContainer" };
        var controlsAsm = typeof(Button).Assembly;
        Type? Find(string n) => controlsAsm.GetType("Avalonia.Controls." + n) ?? controlsAsm.GetType("Avalonia.Controls.Presenters." + n)
            ?? controlsAsm.GetType("Avalonia.Controls.Shapes." + n) ?? controlsAsm.GetType("Avalonia.Controls.Primitives." + n) ?? controlsAsm.GetType("Avalonia.Controls.Documents." + n);
        // 行內文字元素（Run、Bold…）不是 Control（是 TextElement），也一樣沒有範本
        var noTemplate = candidates.Where(n => Find(n) is { } t && !typeof(TemplatedControl).IsAssignableFrom(t)
            && (typeof(Control).IsAssignableFrom(t) || t.Namespace == "Avalonia.Controls.Documents")).ToList();
        var missing = candidates.Where(n => Find(n) is null).ToList();
        if (missing.Count > 0) Console.Error.WriteLine("not found: " + string.Join(", ", missing));
        sb.Append("  \"platform\": \"Avalonia\",\n");
        sb.Append("  \"namespaces\": [\"https://github.com/avaloniaui\"],\n");
        sb.Append($"  \"noTemplate\": [{string.Join(", ", noTemplate.Select(n => "\"" + n + "\""))}],\n");
        sb.Append("  \"noTemplateNote\": \"Elements that are Controls (or inline text elements) but not TemplatedControls (checked by reflection), so they add no chrome of their own.\",\n");
        // 主題資源：Fluent 的範本用 {DynamicResource} 讀這些鍵拿內距、字級、字型。專案自己定義同一個鍵就換掉了內距表量的值
        var themeKeys = ThemeResourceKeys();
        // 專案釘的主題版本不一定是這一版：AVALONIA_ORACLE_UNION_KEYS 指到別的版本產出的表（-p:SemiVersion=12.0.1 建的那支 --chrome-json），
        //   鍵取聯集 —— 只在那一版有的鍵，專案定義了一樣會改掉內距。內距表本身要另外比對過各版相同（不同就不能共用一張表）
        var unionFrom = new List<string>();
        foreach (var path in (Environment.GetEnvironmentVariable("AVALONIA_ORACLE_UNION_KEYS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            using var other = JsonDocument.Parse(File.ReadAllText(path));
            unionFrom.Add(other.RootElement.GetProperty("theme").GetString() ?? path);
            themeKeys = themeKeys.Union(other.RootElement.GetProperty("themeResourceKeys").EnumerateArray().Select(e => e.GetString()!))
                .Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
        }
        var unionNote = unionFrom.Count == 0 ? "" : $" Union with the keys of {string.Join(", ", unionFrom)} (the chrome above measured the same on each).";
        sb.Append($"  \"themeResourceKeys\": [{string.Join(", ", themeKeys.Select(k => JsonSerializer.Serialize(k)))}],\n");
        sb.Append($"  \"themeResourceKeysNote\": \"Keys in {OracleApp.ThemeName}'s resources whose value is a Thickness, a number, a FontFamily, a FontWeight or a GridLength (listed by walking the theme's dictionaries). A project that defines one of these keys changes what the chrome above was measured with.{unionNote}\",\n");
        if (weights.Count > 0)
            sb.Append($"  \"fontWeightNote\": \"fontWeight: {OracleApp.ThemeName} draws the text of these controls in this weight (a style setter: a local FontWeight overrides it, an inherited one does not; measured by --fonts).\",\n");
        sb.Append("  \"controls\": {\n");
        // 視窗：內容區就是 Width（上面量的 windowFrame），本身沒有內距
        rows.Insert(0, ("Window", 0, 0, 0, null, null, 0, "Window.Width is the client width; the frame is outside (windowFrame)"));
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var parts = new List<string> { Invariant($"\"chromeWidth\": {Math.Round(r.Chrome, 3)}") };
            if (r.Pad is { } p) parts.Add(Invariant($"\"padding\": {p}"));
            if (r.Border is { } b) parts.Add(Invariant($"\"border\": {b}"));
            if (r.PadMode is { } pm) parts.Add($"\"paddingMode\": \"{pm}\"");
            if (r.BorderMode is { } bm) parts.Add($"\"borderMode\": \"{bm}\"");
            if (r.MinWidth > 0) parts.Add(Invariant($"\"minWidth\": {r.MinWidth}"));
            if (weights.TryGetValue(r.Name, out var fw)) parts.Add(Invariant($"\"fontWeight\": {fw}"));
            if (r.Note is { } n) parts.Add($"\"note\": {JsonSerializer.Serialize(n)}");
            sb.Append($"    \"{r.Name}\": {{ {string.Join(", ", parts)} }}{(i < rows.Count - 1 ? "," : "")}\n");
        }
        sb.Append("  }\n}\n");
        File.WriteAllText(outPath, sb.ToString());
        Console.Write(sb.ToString());
        return 0;
    }

    /// <summary>FluentTheme 的資源裡、值會改變寬度的鍵（Thickness、數字、字型、字重、GridLength），排序後回傳。</summary>
    private static List<string> ThemeResourceKeys()
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        void Walk(Avalonia.Controls.IResourceProvider? p)
        {
            if (p is not Avalonia.Controls.ResourceDictionary d) return;
            foreach (var k in d.Keys) if (k is string s) keys.Add(s);
            foreach (var m in d.MergedDictionaries) Walk(m);
            foreach (var t in d.ThemeDictionaries.Values) Walk(t as Avalonia.Controls.IResourceProvider);
        }
        foreach (var style in Application.Current!.Styles)
            if (style is Avalonia.Styling.Styles s) Walk(s.Resources as Avalonia.Controls.IResourceProvider);
        return keys.Where(k => Application.Current!.TryGetResource(k, Avalonia.Styling.ThemeVariant.Light, out var v)
                && v is Thickness or double or int or Avalonia.Media.FontFamily or Avalonia.Media.FontWeight or GridLength)
            .ToList();
    }

    /// <summary>表的 theme 欄：主題名加套件版本（FluentTheme 照舊寫成「Avalonia Fluent 12.2.2」，0.15 的表就是這樣寫的）。</summary>
    private static string ThemeLabel()
    {
        var avalonia = typeof(Application).Assembly.GetName().Version!.ToString(3);
        var style = Application.Current!.Styles[0].GetType().Assembly.GetName();
        return OracleApp.ThemeName == "FluentTheme" ? $"Avalonia Fluent {avalonia}"
            : $"{OracleApp.ThemeName} {style.Name} {style.Version!.ToString(style.Version.Revision > 0 ? 4 : 3)} on Avalonia {avalonia}";
    }

    private static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
