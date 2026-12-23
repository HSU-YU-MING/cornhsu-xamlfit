// AvaloniaOracle —— 拿 Avalonia 自己（headless 平台＋Skia，真的排字）當真值，量 XamlFit 要支援 Avalonia 之前得先知道的事。
//
// 跟 LayoutOracle（WPF）不一樣的地方：這裡不開真的視窗，Avalonia 的 headless 平台照樣跑完整的版面與排字
// （UseHeadlessDrawing = false 才是 Skia＋HarfBuzz；true 的話字寬是假的）。所以 Linux／macOS 也跑得起來 ——
// 預設字型跟著平台走（Skia 的 SKTypeface.Default），那一格的答案要在每個平台各跑一次。
//
// 拋棄式工具。用法（build 前先設 AVALONIA_TELEMETRY_OPTOUT=1，Avalonia.BuildServices 會在建置時送統計）：
//   dotnet run -c Release                 Fluent 主題＋內嵌 Inter（WithInterFont）
//   dotnet run -c Release -- --no-inter   Fluent 主題、沒有內嵌 Inter：預設字型落到平台那一支
//   dotnet run -c Release -- --chrome-json <out>   產生 avalonia-fluent-chrome.json（見 Generate.cs）
//   dotnet run -c Release -- --layout [--only 名稱]  同一段 XAML 給 Avalonia 與 XamlFit 的解析器比寬度（見 Layout.cs）
//   dotnet run -c Release -- --dump-inter <dir>    倒出 Avalonia 內嵌的 Inter 字型檔（給 xamlfit fonts export）
//
// 印三段：
//   1. 預設字型與字級：沒寫 FontFamily／FontSize 的 TextBlock、Button 裡的字，實際用哪支字型、幾號字
//   2. 控制項預設值：Fluent 主題下的 Padding／BorderThickness／MinHeight，以及「放一段字之後比字寬多出幾 px」
//   3. 字寬：同一段字，Avalonia 排出來多寬 vs XamlFit 拿 Inter 的度量算出來多寬（只在有 Inter 時）

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using XamlFit.Core.Fonts;
using XamlFit.Core.OpenType;
using FontMetrics = XamlFit.Core.Fonts.FontMetrics;

internal sealed class OracleApp : Application
{
    /// <summary>
    /// AVALONIA_ORACLE_THEME=simple|semi|fluentavalonia|suki 換主題（不給 = FluentTheme，0.15 以前的真值）。
    /// 名字寫進 --chrome-json 的 theme 欄，所以一份表自己說得出它是哪一套主題量的。
    /// </summary>
    /// 「base+companion+…」：companion 是附屬主題（ursa／aedit／dialoghost／suki），加在 base 後面 —— 跟 XamlA11y 的 AvaloniaOracle 同一個寫法。
    /// 疊了附屬主題的表拿去跟只有 base 的那一份比，一樣就是「疊上去，內距一格都沒變」。
    private static readonly string[] Spec = (Environment.GetEnvironmentVariable("AVALONIA_ORACLE_THEME") ?? "fluent").Trim().ToLowerInvariant().Split('+');

    public static string ThemeName { get; } = Spec[0] switch
    {
        "simple" => "SimpleTheme",
        "semi" => "SemiTheme",
        "fluentavalonia" => "FluentAvaloniaTheme",
        "suki" => "SukiTheme",
        "fluent" or "" => "FluentTheme",
        var other => throw new ArgumentException("AVALONIA_ORACLE_THEME: " + other),
    };

    public static IReadOnlyList<string> Companions { get; } = Spec.Skip(1).Select(c => c switch
    {
        "ursa" => "UrsaSemiTheme",
        "aedit" => "AvaloniaEditSemiTheme",
        "dialoghost" => "DialogHostStyles",
        "suki" => "SukiTheme",
        var other => throw new ArgumentException("AVALONIA_ORACLE_THEME companion: " + other),
    }).ToArray();

    public override void Initialize()
    {
        Styles.Add(Create(ThemeName));
        foreach (var c in Companions) Styles.Add(Create(c));
    }

    private static Avalonia.Styling.IStyle Create(string name) => name switch
    {
        "SimpleTheme" => new Avalonia.Themes.Simple.SimpleTheme(),
        "SemiTheme" => new Semi.Avalonia.SemiTheme(),
        "FluentAvaloniaTheme" => new FluentAvalonia.Styling.FluentAvaloniaTheme(),
        "SukiTheme" => new SukiUI.SukiTheme(),
        "UrsaSemiTheme" => new Ursa.Themes.Semi.UrsaSemiTheme(),
        "AvaloniaEditSemiTheme" => new Semi.Avalonia.AvaloniaEdit.AvaloniaEditSemiTheme(),
        "DialogHostStyles" => new DialogHostAvalonia.DialogHostStyles(),
        _ => new FluentTheme(),
    };
}

internal static class WithInter
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<OracleApp>()
        .UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

internal static class WithoutInter
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<OracleApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

internal static class Program
{
    private static readonly string[] Samples =
    [
        "OK", "Cancel", "Save changes", "Hello, World!",
        "The quick brown fox jumps over the lazy dog",
        "AVAWAY Tolerance 1234567890", "Ünïcödé façade — naïve",
    ];

    private static int Main(string[] args)
    {
        var gen = Array.IndexOf(args, "--chrome-json") is var ci and >= 0 ? ("chrome", args[ci + 1])
            : Array.IndexOf(args, "--dump-inter") is var di and >= 0 ? ("inter", args[di + 1])
            : args.Contains("--fonts") ? ("fonts", null)
            : args.Contains("--tree") ? ("tree", args[Array.IndexOf(args, "--tree") + 1]) : args.Contains("--layout") ? ("layout", Array.IndexOf(args, "--only") is var oi and >= 0 ? args[oi + 1] : null) : (null, null);
        if (gen.Item1 is not null)
        {
            using var g = HeadlessUnitTestSession.StartNew(typeof(WithInter));
            return g.Dispatch(() => gen.Item1 switch { "chrome" => Generate.ChromeJson(gen.Item2!), "inter" => Generate.DumpInter(gen.Item2!), "tree" => DebugTree.Run(gen.Item2!), "fonts" => FontsProbe.Run(), _ => Layout.Run(gen.Item2) }, CancellationToken.None).GetAwaiter().GetResult();
        }
        var inter = !args.Contains("--no-inter");
        using var session = HeadlessUnitTestSession.StartNew(inter ? typeof(WithInter) : typeof(WithoutInter));
        return session.Dispatch(() => Run(inter), CancellationToken.None).GetAwaiter().GetResult();
    }

    private static int Run(bool inter)
    {
        Console.WriteLine($"Avalonia {typeof(Application).Assembly.GetName().Version}  OS {System.Runtime.InteropServices.RuntimeInformation.OSDescription}  inter={inter}");
        Console.WriteLine($"FontManager.DefaultFontFamily = {FontManager.Current.DefaultFontFamily.Name}");

        // ---- 1. 預設字型與字級 ----
        var tb = new TextBlock { Text = "Hello" };
        var btn = new Button { Content = "Hello" };
        var box = new TextBox { Text = "Hello" };
        var win = Host(new StackPanel { Children = { tb, btn, box } });
        Console.WriteLine();
        Console.WriteLine("== 1. defaults (nothing set in XAML)");
        Describe("TextBlock", tb);
        Describe("Button > TextBlock", Inner<TextBlock>(btn) ?? (Control?)Inner<ContentPresenter>(btn));
        Describe("TextBox > TextPresenter", Inner<TextPresenter>(box));
        win.Close();

        // ---- 2. 控制項預設值 ----
        Console.WriteLine();
        Console.WriteLine("== 2. Fluent control chrome (content \"Hello\")");
        Console.WriteLine($"{"control",-14} {"padding",-16} {"border",-10} {"minH",5} {"minW",5} {"size",5} {"width",7} {"text",7} {"extra",6} {"height",6}");
        var text = Measure("Hello", null, null);
        foreach (var c in new Control[]
                 {
                     new Button { Content = "Hello" }, new ToggleButton { Content = "Hello" }, new RepeatButton { Content = "Hello" },
                     new CheckBox { Content = "Hello" }, new RadioButton { Content = "Hello" }, new Label { Content = "Hello" },
                     new TextBox { Text = "Hello" }, new ComboBox { ItemsSource = new[] { "Hello" }, SelectedIndex = 0 },
                     new ListBoxItem { Content = "Hello" }, new ComboBoxItem { Content = "Hello" }, new TabItem { Header = "Hello" },
                     new MenuItem { Header = "Hello" }, new Expander { Header = "Hello" }, new ToggleSwitch { Content = "Hello" },
                     new HyperlinkButton { Content = "Hello" }, new SplitButton { Content = "Hello" }, new DropDownButton { Content = "Hello" },
                 })
        {
            var host = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            c.HorizontalAlignment = HorizontalAlignment.Left;
            host.Children.Add(c);
            var w = Host(host);
            var pad = c is TemplatedControl tc ? Fmt(tc.Padding) : "-";
            var bt = c is TemplatedControl tc2 ? Fmt(tc2.BorderThickness) : "-";
            var size = c is TemplatedControl tc3 ? tc3.FontSize : double.NaN;
            Console.WriteLine($"{c.GetType().Name,-14} {pad,-16} {bt,-10} {c.MinHeight,5:0.##} {c.MinWidth,5:0.##} {size,5:0.##} {c.Bounds.Width,7:F2} {text,7:F2} {c.Bounds.Width - text,6:F2} {c.Bounds.Height,6:F2}");
            w.Close();
        }

        // ---- 3. 字寬：Avalonia vs XamlFit（Inter 的度量） ----
        if (!inter) return 0;
        Console.WriteLine();
        Console.WriteLine("== 3. text width: Avalonia (Skia+HarfBuzz) vs XamlFit TextMeasure on the embedded Inter");
        var metrics = LoadInter();
        if (metrics is null) { Console.WriteLine("Inter not found in Avalonia.Fonts.Inter assets"); return 2; }
        var worst = 0.0;
        foreach (var size in new[] { 12.0, 14.0, 16.0, 20.0 })
        foreach (var s in Samples)
        {
            var ava = Measure(s, null, size);
            var xf = TextMeasure.Measure(s, [metrics], size);
            var d = xf.WidthPx - ava;
            worst = Math.Max(worst, Math.Abs(d));
            Console.WriteLine($"{size,4} {ava,9:F3} {xf.WidthPx,9:F3} {d,8:F3}{(xf.IsReliable ? "" : "  (unreliable: " + xf.UnreliableReason + ")")}  {s}");
        }
        Console.WriteLine($"worst |XamlFit - Avalonia| = {worst:F3} px");
        return 0;
    }

    private static FontMetrics? LoadInter()
    {
        foreach (var uri in AssetLoader.GetAssets(new Uri("avares://Avalonia.Fonts.Inter/Assets"), null))
        {
            using var st = AssetLoader.Open(uri);
            using var ms = new MemoryStream();
            st.CopyTo(ms);
            var all = FontMetricsExtractor.FromBytes(ms.ToArray());
            Console.WriteLine($"asset {uri.AbsolutePath}: {string.Join(", ", all.Select(m => $"{m.Family} {m.Weight}{(m.Style == FontStyleKind.Normal ? "" : " " + m.Style)}{(m.Variable ? " var" : "")}"))}");
            var hit = all.FirstOrDefault(m => m.Family == "Inter" && m.Weight == 400 && m.Style == FontStyleKind.Normal);
            if (hit is not null) return hit;
        }
        return null;
    }

    private static double Measure(string s, FontFamily? family, double? size)
    {
        var t = new TextBlock { Text = s };
        if (family is not null) t.FontFamily = family;
        if (size is { } z) t.FontSize = z;
        var w = Host(new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { t } });
        var width = t.DesiredSize.Width;
        w.Close();
        return width;
    }

    private static Window Host(Control content)
    {
        var w = new Window { Width = 2000, Height = 1000, Content = content, SizeToContent = SizeToContent.Manual };
        w.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return w;
    }

    private static T? Inner<T>(Control c) where T : Control => c.GetVisualDescendants().OfType<T>().FirstOrDefault();

    private static void Describe(string label, Control? c)
    {
        if (c is null) { Console.WriteLine($"{label,-24} (not found)"); return; }
        var fam = c.GetValue(TextElement.FontFamilyProperty);
        var size = c.GetValue(TextElement.FontSizeProperty);
        var typeface = new Typeface(fam);
        var resolved = FontManager.Current.TryGetGlyphTypeface(typeface, out var g) ? g.FamilyName : "(none)";
        Console.WriteLine($"{label,-24} FontFamily=\"{fam}\"  FontSize={size}  resolves to \"{resolved}\"");
    }

    private static string Fmt(Thickness t) => t.Left == t.Right && t.Top == t.Bottom && t.Left == t.Top ? $"{t.Left:0.##}" : $"{t.Left:0.##},{t.Top:0.##},{t.Right:0.##},{t.Bottom:0.##}";
}
