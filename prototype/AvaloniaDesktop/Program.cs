// 用法：fitdesktop <輸出資料夾> [--no-inter]
// 開真的桌面視窗（不是 headless），量 AvaloniaOracle 量過的三件事，寫進 <輸出資料夾>：
//   chrome.json  —— Generate.ChromeJson 原封不動（跟 src/XamlFit.Core/avalonia-fluent-chrome.json 比，generatedOn 與說明文字以外要一樣）
//   texts.txt    —— 預設字型解析到哪一支、AvaloniaOracle 的那七段字在 12／14／16／20 號排出來多寬（跟 headless 的 `dotnet run` 第 3 段比）
//   window.txt   —— Window.Width=500 時客戶區與外框各多寬（headless 沒有外框）
// 量完自己結束，最後寫 <輸出資料夾>/done。量的時候會一直開關視窗。
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

internal sealed class OracleApp : Application
{
    public static string ThemeName => "FluentTheme";
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
        {
            d.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.UIThread.Post(() => { var code = Desk.Run(); d.Shutdown(code); }, DispatcherPriority.Background);
        }
        base.OnFrameworkInitializationCompleted();
    }
}

internal static class Desk
{
    public static string Out = ".";
    public static bool Inter = true;

    private static readonly string[] Samples =
    [
        "OK", "Cancel", "Save changes", "Hello, World!",
        "The quick brown fox jumps over the lazy dog",
        "AVAWAY Tolerance 1234567890", "Ünïcödé façade — naïve",
    ];

    public static int Run()
    {
        Directory.CreateDirectory(Out);
        var code = Generate.ChromeJson(Path.Combine(Out, "chrome.json"));

        var t = new List<string> { $"# Avalonia {typeof(Application).Assembly.GetName().Version}, FluentTheme, desktop {System.Runtime.InteropServices.RuntimeInformation.OSDescription} {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}, inter={Inter}" };
        t.Add($"default|{FontManager.Current.DefaultFontFamily.Name}");
        var tb = new TextBlock { Text = "Hello" };
        var w0 = Host(new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { tb } });
        var fam = tb.GetValue(TextElement.FontFamilyProperty);
        var resolved = FontManager.Current.TryGetGlyphTypeface(new Typeface(fam), out var g) ? g.FamilyName : "(none)";
        t.Add($"textblock|FontFamily={fam}|FontSize={tb.GetValue(TextElement.FontSizeProperty)}|resolves={resolved}");
        w0.Close();
        foreach (var size in new[] { 12.0, 14.0, 16.0, 20.0 })
            foreach (var s in Samples)
            {
                var x = new TextBlock { Text = s, FontSize = size };
                var w = Host(new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { x } });
                t.Add(FormattableString.Invariant($"width|{size}|{x.DesiredSize.Width:F3}|{s}"));
                w.Close();
            }
        File.WriteAllLines(Path.Combine(Out, "texts.txt"), t);

        var content = new Border();
        var win = new Window { Width = 500, Height = 300, Content = content };
        win.Show();
        Dispatcher.UIThread.RunJobs();
        File.WriteAllLines(Path.Combine(Out, "window.txt"),
        [
            FormattableString.Invariant($"Width|{win.Width}"),
            FormattableString.Invariant($"ClientSize|{win.ClientSize.Width}x{win.ClientSize.Height}"),
            FormattableString.Invariant($"content|{content.Bounds.Width}x{content.Bounds.Height}"),
            FormattableString.Invariant($"FrameSize|{(win.FrameSize is { } f ? $"{f.Width}x{f.Height}" : "-")}"),
            FormattableString.Invariant($"RenderScaling|{win.RenderScaling}"),
            $"WindowDecorations|{win.WindowDecorations}",
        ]);
        win.Close();
        File.WriteAllText(Path.Combine(Out, "done"), code.ToString());
        return code;
    }

    private static Window Host(Control c)
    {
        var w = new Window { Width = 2000, Height = 1000, Content = c, SizeToContent = SizeToContent.Manual };
        w.Show();
        Dispatcher.UIThread.RunJobs();
        return w;
    }
}

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: fitdesktop <out-dir> [--no-inter]"); return 2; }
        Desk.Out = args[0];
        Desk.Inter = !args.Contains("--no-inter");
        var b = AppBuilder.Configure<OracleApp>().UsePlatformDetect();
        if (Desk.Inter) b = b.WithInterFont();
        return b.StartWithClassicDesktopLifetime(args);
    }
}
