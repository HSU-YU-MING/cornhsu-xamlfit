// --fonts：主題給每一種控制項畫字用的字型，跟一個什麼都沒設的 TextBlock 比（AVALONIA_ORACLE_THEME 換主題）。
// 為什麼要量：Semi 的 Button 字是 SemiBold（同一段字寬 57.3 對 56），XamlFit 照一般字重量旁邊那顆按鈕就多給了 1～2 px
// —— 那是 --layout 在 Semi 底下抓到的高估。內距表量的是外框，量不到字；這一段量字。
//
// 每一種控制項印三列：
//   drawn   預設畫出來的字（家族、字級、字重、字型樣式），跟 TextBlock 不一樣的才標 *
//   local   控制項本地寫 FontWeight=Thin、FontSize=31 之後畫出來的字：跟著變 = 主題的值是控制項的樣式 Setter（本地值贏），
//           沒跟著變 = 主題把字型寫死在範本裡（本地值蓋不過）
//   inner   內容是一個 TextBlock 元素（不是字串）時，那個 TextBlock 畫出來的字（從控制項繼承，還是另有來源）
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

internal static class FontsProbe
{
    public static readonly (string Name, Func<object, Control> Make)[] Controls =
    [
        ("Button", c => new Button { Content = c }),
        ("ToggleButton", c => new ToggleButton { Content = c }),
        ("RepeatButton", c => new RepeatButton { Content = c }),
        ("CheckBox", c => new CheckBox { Content = c }),
        ("RadioButton", c => new RadioButton { Content = c }),
        ("Label", c => new Label { Content = c }),
        ("ContentControl", c => new ContentControl { Content = c }),
        ("UserControl", c => new UserControl { Content = c }),
        ("TextBox", c => new TextBox { Text = c as string ?? "Xy" }),
    ];

    public static int Run()
    {
        var plain = new TextBlock { Text = "Xy" };
        var w = Host(plain);
        var baseline = Describe(plain);
        w.Close();
        Console.WriteLine($"theme: {OracleApp.ThemeName}");
        Console.WriteLine($"TextBlock      {baseline}");
        foreach (var (name, make) in Controls)
        {
            var drawn = Drawn(make("Xy"), null);
            var local = name == "TextBox" ? Drawn(make("Xy"), c => { c.SetValue(TemplatedControl.FontWeightProperty, FontWeight.Thin); c.SetValue(TemplatedControl.FontSizeProperty, 31d); })
                : Drawn(make("Xy"), c => { c.SetValue(TemplatedControl.FontWeightProperty, FontWeight.Thin); c.SetValue(TemplatedControl.FontSizeProperty, 31d); });
            var inner = name == "TextBox" ? "-" : Drawn(make(new TextBlock { Text = "Xy" }), null);
            Console.WriteLine($"{name,-14} drawn {Mark(drawn, baseline)}");
            Console.WriteLine($"{"",-14} local {local}");
            Console.WriteLine($"{"",-14} inner {Mark(inner, baseline)}");
        }
        return 0;
    }

/// <summary>
    /// 主題畫字用的字重跟一般 TextBlock 不一樣的控制項（給表的 fontWeight 欄）。家族或字級不一樣的印到 stderr 並回 null ——
    /// 表沒有欄位裝那個，照舊量會量錯。本地寫的字重蓋不過主題的（寫死在範本裡）也回 null：改寫時「本地有寫就不補」就不成立。
    /// </summary>
    public static Dictionary<string, int>? Weights()
    {
        var plain = new TextBlock { Text = "Xy" };
        var w = Host(plain);
        var (bf, bs, bw) = Font(plain);
        w.Close();
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var ok = true;
        foreach (var (name, make) in Controls)
        {
            if (DrawnFont(make("Xy"), null) is not { } d) { Console.Error.WriteLine($"{name}: no text drawn"); ok = false; continue; }
            if (d.Family != bf || d.Size != bs) { Console.Error.WriteLine($"{name}: theme draws {d.Family} {d.Size}, TextBlock {bf} {bs}"); ok = false; }
            if (d.Weight == bw) continue;
            var local = DrawnFont(make("Xy"), c => c.SetValue(TemplatedControl.FontWeightProperty, FontWeight.Thin));
            if (local is not { Weight: 100 }) { Console.Error.WriteLine($"{name}: a local FontWeight does not override the theme's {d.Weight}"); ok = false; }
            result[name] = d.Weight;
        }
        return ok ? result : null;
    }

    private static (string Family, double Size, int Weight)? DrawnFont(Control c, Action<Control>? tweak)
    {
        c.HorizontalAlignment = HorizontalAlignment.Left;
        tweak?.Invoke(c);
        var w = Host(c);
        Control? text = c.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault()
            ?? (Control?)c.GetVisualDescendants().OfType<TextBlock>().LastOrDefault();
        var result = text is null ? ((string, double, int)?)null : Font(text);
        w.Close();
        return result;
    }

    private static (string Family, double Size, int Weight) Font(Control t) =>
        (t.GetValue(TextElement.FontFamilyProperty).ToString(), t.GetValue(TextElement.FontSizeProperty), (int)t.GetValue(TextElement.FontWeightProperty));


    private static string Mark(string s, string baseline) => s == baseline ? s : s + "  *";

    private static string Drawn(Control c, Action<Control>? tweak)
    {
        c.HorizontalAlignment = HorizontalAlignment.Left;
        tweak?.Invoke(c);
        var w = Host(c);
        Control? text = c.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault()
            ?? (Control?)c.GetVisualDescendants().OfType<TextBlock>().LastOrDefault();
        var result = text is null ? "(no text drawn)" : Describe(text);
        w.Close();
        return result;
    }

    private static string Describe(Control t)
    {
        var family = t.GetValue(TextElement.FontFamilyProperty);
        var size = t.GetValue(TextElement.FontSizeProperty);
        var weight = t.GetValue(TextElement.FontWeightProperty);
        var style = t.GetValue(TextElement.FontStyleProperty);
        return string.Create(CultureInfo.InvariantCulture, $"{family} | {size} | {(int)weight} | {style}");
    }

    private static Window Host(Control c)
    {
        var w = new Window { Width = 2000, Height = 400, Content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Children = { c } } };
        w.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return w;
    }
}
