// WinUI 3 的真值。開一個真的 WinUI 視窗，在 App **裡面**讀版面排出來的大小，寫進檔案就結束。
//   --env <out>                 預設字型、字級、縮放（每一個量測都要先知道自己在哪個環境量的）
//   --chrome-json <out>         控制項外框表，格式跟 src/XamlFit.Core/control-chrome.json 一樣（ChromeTable.Parse 讀得懂）
//   --text <in> <out>           字寬：in 一行一句「家族|字重|字級|文字」，out 一行「家族|字重|字級|排版捨入後|不捨入|文字」
//   --layout <out>              版面：同一段 XAML 給 WinUI 與 XamlFit 逐案比（Layout.cs；要 XF_METRICS）
// 任何例外都寫進輸出檔（error|…），不讓 App 默默消失 —— async 與 Loaded 裡的例外只會讓行程以 0xC000027B 結束（XamlA11y 坑 142）。
using System.Globalization;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace WinUiOracle;

internal static partial class Oracle
{
    private static Window? _window;
    private static Canvas _canvas = new();
    private static string _out = "";

    public static void Start()
    {
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        _out = args.Length >= 2 ? args[^1] : Path.Combine(Path.GetTempPath(), "winuioracle-fit.txt");
        _window = new Window { Title = "XamlFit WinUI oracle", Content = _canvas };
        _canvas.Loaded += (_, _) =>
        {
            string text;
            try { text = Run(args); }
            catch (Exception ex) { text = "error|" + ex.GetType().Name + ": " + ex.Message.ReplaceLineEndings(" ") + "\n" + ex.StackTrace; }
            File.WriteAllText(_out, text, new UTF8Encoding(false));
            Application.Current.Exit();
        };
        _window.Activate();
    }

    private static string Run(string[] args) => args.FirstOrDefault() switch
    {
        "--env" => Env(),
        "--chrome-json" => ChromeJson(),
        "--chrome-rounded" => SetRounded(),
        "--text" => Text(File.ReadAllLines(args[1])),
        "--layout" => LayoutCases(),
        _ => "error|usage: winuioracle --env|--chrome-json <out> | --text <in> <out> | --layout <out>",
    };

    private static string SetRounded() { Rounded = true; return ChromeJson(); }

    internal static string I(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    /// <summary>放進畫布、排版、回傳；用完要 <see cref="Remove"/>。畫布給無限大的空間，所以量到的是元素自己要的大小。</summary>
    internal static T Show<T>(T e) where T : FrameworkElement
    {
        _canvas.Children.Add(e);
        _canvas.UpdateLayout();
        return e;
    }

    internal static void Remove(FrameworkElement e) => _canvas.Children.Remove(e);

    internal static double Scale => _canvas.XamlRoot?.RasterizationScale ?? double.NaN;

    private static string Env()
    {
        var tb = Show(new TextBlock { Text = "Hello" });
        var b = Show(new Button { Content = "Hello" });
        var sb = new StringBuilder();
        sb.AppendLine(I($"scale|{Scale}"));
        sb.AppendLine($"textblock.font|{tb.FontFamily.Source}");
        sb.AppendLine(I($"textblock.size|{tb.FontSize}"));
        sb.AppendLine($"button.font|{b.FontFamily.Source}");
        sb.AppendLine(I($"button.size|{b.FontSize}"));
        foreach (var key in (string[])["ContentControlThemeFontFamily", "ControlContentThemeFontSize", "BodyTextBlockFontSize"])
            sb.AppendLine($"resource.{key}|" + (Application.Current.Resources.TryGetValue(key, out var v) ? v is FontFamily f ? f.Source : Convert.ToString(v, CultureInfo.InvariantCulture) : "(none)"));
        sb.AppendLine(I($"textblock.layoutRounding|{tb.UseLayoutRounding}"));
        Remove(tb);
        Remove(b);
        return sb.ToString();
    }

    /// <summary>XF_METRICS 指向一份 <c>xamlfit fonts export</c> 的度量檔時，每一句另外印 XamlFit 算的寬（不捨入）與差。
    /// ⚠ 那份檔是這台機器授權的字型算出來的，只放在暫存區，不進任何 repo。</summary>
    private static XamlFit.Core.Fonts.FontResolver? Fonts() =>
        Environment.GetEnvironmentVariable("XF_METRICS") is { Length: > 0 } path
            ? new XamlFit.Core.Fonts.FontResolver(XamlFit.Core.Fonts.MetricsFile.Load(path).ToMetrics()) { AutoFallback = false }
            : null;

    private static string Text(string[] lines)
    {
        var sb = new StringBuilder();
        var fonts = Fonts();
        sb.AppendLine(I($"scale|{Scale}"));
        sb.AppendLine(fonts is null ? "# family|weight|size|rounded|raw|text" : "# family|weight|size|rounded|raw|xamlfit|xamlfit-raw|text");
        foreach (var line in lines)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var p = line.Split('|', 4);
            var size = double.Parse(p[2], CultureInfo.InvariantCulture);
            var weight = new FontWeight((ushort)int.Parse(p[1], CultureInfo.InvariantCulture));
            TextBlock Make(bool rounding) => new()
            {
                Text = p[3],
                FontSize = size,
                FontWeight = weight,
                UseLayoutRounding = rounding,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = p[0] == "" ? (FontFamily)Application.Current.Resources["ContentControlThemeFontFamily"] : new FontFamily(p[0]),
            };
            var a = Show(Make(true));
            var b = Show(Make(false));
            if (fonts is null) sb.AppendLine(I($"{p[0]}|{p[1]}|{p[2]}|{a.DesiredSize.Width}|{b.DesiredSize.Width}|{p[3]}"));
            else
            {
                var lk = fonts.Resolve(p[0] == "" ? null : p[0], int.Parse(p[1], CultureInfo.InvariantCulture), XamlFit.Core.Fonts.FontStyleKind.Normal, "Segoe UI");
                var m = XamlFit.Core.Fonts.TextMeasure.Measure(p[3], lk, size);
                var xf = m.IsReliable ? I($"{m.WidthPx:0.###}") : "n/a:" + m.UnreliableReason;
                sb.AppendLine(I($"{p[0]}|{p[1]}|{p[2]}|{a.DesiredSize.Width:0.###}|{b.DesiredSize.Width:0.###}|{xf}|{(m.IsReliable ? (m.WidthPx - b.DesiredSize.Width).ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture) : "")}|{p[3]}"));
            }
            Remove(a);
            Remove(b);
        }
        return sb.ToString();
    }

    // Chrome.cs／Layout.cs 跟 prototype/UwpOracle 共用；這幾個是兩邊不一樣的地方
    private static string TableTheme() => $"WinUI 3 (Windows App SDK {Microsoft.Windows.ApplicationModel.WindowsAppRuntime.ReleaseInfo.AsString}) default theme";

    private const string TableNote = "Horizontal chrome in DIPs around the content of WinUI 3's built-in controls under the default (XamlControlsResources) theme. Generated by prototype/WinUiOracle --chrome-json inside a real WinUI window, not hand-copied from generic.xaml.";

    private const string TablePlatform = "WinUI";

    private static XamlFit.Core.Layout.ChromeTable LayoutTable() => XamlFit.Core.Layout.ChromeTable.WinUi();

    internal static FrameworkElement Load(string xaml) =>
        (FrameworkElement)XamlReader.Load(xaml);
}
