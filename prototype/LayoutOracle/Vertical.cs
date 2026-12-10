// 垂直那一側的真值。`dotnet run -c Release -- --vertical`
//
// 為什麼要有這一支：`FitKind.VerticalClip` 是 Fail 級的規則，但 2026-12-10 之前
// **一個 WPF 對照案例都沒有** —— 它是分析器裡唯一會擋別人 PR、卻沒有真值撐著的規則。
// 行高還用了一條沒人驗過的公式（度量表的 hhea），而這支程式自己量換行用的是另一條
// （`FontSize × FontFamily.LineSpacing`）。兩條都對不上的話，誤報會直接擋版。
//
// 三關：
//   1. 行高公式：WPF 的 FontFamily.LineSpacing 要等於度量表的 (asc − desc + gap) / upem
//   2. WPF 到底怎麼處理「放不下的高度」：排不排、裁不裁、ActualHeight 回報什麼
//   3. 同一段 XAML，XamlFit 的 VerticalClip 有沒有跟 WPF 的事實一致
//
// ⚠ 第 2 關量出來的事情違反直覺，寫在這裡免得以後有人「照直覺修正」：
//   宣告 Height="40" 的 TextBlock，文字換成 8 行的時候 **ActualHeight 是 121.92 不是 40**
//   （DesiredSize 才是 40），而且 glyph 一個都沒少 —— 也就是 **clipped 是 false、字掉在框外面**。
//   只有同時開 TextTrimming，WPF 才真的只排 2 行並裁掉。
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using XamlFit.Core.Analysis;
using XamlFit.Core.Fonts;
using XamlFit.Core.Layout;
using XamlFit.Core.OpenType;
using XamlFit.Core.Xaml;

internal static class Vertical
{
    private const string Ns =
        "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
        "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

    /// <summary>24 個字，在 200 寬裡每個字一行上下，夠排出很多行。</summary>
    private static readonly string Long = string.Join(' ', Enumerable.Repeat("wrapping", 24));

    /// <summary>一個垂直案例的真值。</summary>
    /// <param name="Lines">WPF 實際排出幾行（算不同的基線）。</param>
    /// <param name="Clipped">畫出來的 glyph 不等於整個字串 —— 真的被裁了。</param>
    /// <param name="WantsVerticalClip">XamlFit 的靜態規則**應該**報 VerticalClip 嗎。</param>
    private sealed record VCase(string Name, string Xaml, int Lines, bool Clipped, bool WantsVerticalClip);

    public static int Run(FontResolver fonts, ChromeTable chrome)
    {
        var bad = 0;
        bad += Formula(fonts);
        bad += Behaviour(fonts, chrome);
        Console.WriteLine();
        Console.WriteLine(bad == 0 ? "vertical: all facts match" : $"vertical: {bad} mismatch(es)");
        return bad;
    }

    // ── 1. 行高公式 ───────────────────────────────────────────────────────
    private static int Formula(FontResolver fonts)
    {
        Console.WriteLine("=== 1. 行高：WPF 的 FontFamily.LineSpacing vs 度量表的 (asc − desc + gap) / upem ===");
        Console.WriteLine($"{"family",-26} {"WPF",11} {"metrics",11} {"diff",11}  verdict");
        Console.WriteLine(new string('-', 80));
        var bad = 0;
        var checked_ = 0;
        var withGap = 0;

        // ⚠ 這份清單裡要有一支 lineGap 不是 0 的，不然公式裡的 `+ gap` 等於沒驗到
        //   （Segoe UI 與正黑體 UI 都是 0，Consolas 是 350）。Program.LoadFonts 的清單裡沒有
        //   Consolas，而那份清單餵著另外 285 個寬度案例 —— 為了這一關去動它會連帶改掉那些案例的
        //   字型鏈，所以 Metrics 自己去系統字型資料夾讀。
        //
        // ⚠ **少一支字型不算這一關失敗。** 正黑體 UI 是繁中 Windows 才一定有的；在別的機器
        //   （GitHub 的 windows runner）上找不到它而判紅，是為了跟這一關無關的理由擋人，
        //   而假警報會讓人把整關關掉（憲法第 4 條）。少的那一支報成 SKIP。
        //   擋的是另一件事：**最後要真的驗到東西**，而且要驗到一支 lineGap 不是 0 的 —— 見迴圈後面。
        foreach (var family in (string[])["Segoe UI", "Microsoft JhengHei UI", "Consolas"])
        {
            var wpf = new FontFamily(family).LineSpacing;
            var m = Metrics(fonts, family);
            if (m is null)
            {
                Console.WriteLine($"{family,-26} {wpf,11:F6} {"(no metrics)",11} {"-",11}  SKIP (這台機器沒有這支字型)");
                continue;
            }
            checked_++;
            if (m.LineGap != 0) withGap++;
            var mine = m.UnitsPerEm == 0 ? 0 : (double)m.LineHeight / m.UnitsPerEm;
            var gap = m.LineGap == 0 ? "" : $"  (lineGap {m.LineGap})";
            var diff = Math.Abs(wpf - mine);
            // 兩邊都是同一組 16 位元整數除以 upem，所以該是逐位元組相同，不是「接近」
            var ok = diff < 1e-9;
            if (!ok) bad++;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{family,-26} {wpf,11:F6} {mine,11:F6} {diff,11:E2}  {(ok ? "exact" : "WRONG: 公式對不上")}{gap}"));
        }

        // 全部 SKIP 掉的話上面一行 WRONG 都不會印，而「沒有 WRONG」看起來就像通過了 ——
        // 那正是憲法第 2 條要分開的兩件事。驗到 0 支、或一支 lineGap 都沒驗到，都是這一關失敗。
        if (checked_ == 0)
        {
            Console.WriteLine("WRONG: 一支字型都量不到，這一關什麼都沒驗 —— 不要讀成通過");
            bad++;
        }
        else if (withGap == 0)
        {
            Console.WriteLine($"WRONG: 量到的 {checked_} 支 lineGap 都是 0，公式裡的 + gap 這一項沒驗到");
            bad++;
        }
        return bad;
    }

    /// <summary>這個家族的 Regular 度量。解析器裡沒有就直接從系統字型資料夾讀 —— 公式對不對
    /// 跟字型是從哪裡讀來的無關，而少一支就等於少驗一項。</summary>
    private static FontMetrics? Metrics(FontResolver fonts, string family)
    {
        var lookup = fonts.Resolve(family, 400, FontStyleKind.Normal, family, "en");
        if (lookup.Chain.Count > 0 && string.Equals(lookup.Chain[0].Family, family, StringComparison.OrdinalIgnoreCase))
            return lookup.Chain[0];

        var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var file in Directory.EnumerateFiles(dir, "*.tt?"))
        {
            FontMetrics[] read;
            try { read = [.. FontMetricsExtractor.FromFile(file)]; }
            catch { continue; }   // 字型資料夾裡有壞檔是常態
            foreach (var m in read)
                if (string.Equals(m.Family, family, StringComparison.OrdinalIgnoreCase)
                    && m.Weight == 400 && m.Style == FontStyleKind.Normal)
                    return m;
        }
        return null;
    }

    // ── 2＋3. WPF 的行為，以及 XamlFit 說的話 ────────────────────────────
    private static int Behaviour(FontResolver fonts, ChromeTable chrome)
    {
        Console.WriteLine();
        Console.WriteLine("=== 2＋3. 放不下的高度：WPF 怎麼做，XamlFit 怎麼說 ===");
        Console.WriteLine($"{"case",-40} {"lines",5} {"Desired",8} {"Actual",8} {"clip",5} {"outside",7} " +
            $"{"XamlFit",9}  verdict");
        Console.WriteLine(new string('-', 112));
        var bad = 0;

        foreach (var c in Cases())
        {
            // --- WPF ---
            var window = (Window)XamlReader.Parse(c.Xaml);
            window.Left = -20000; window.Top = -20000; window.ShowInTaskbar = false; window.ShowActivated = false;
            window.Show();
            window.UpdateLayout();
            var block = (TextBlock)window.FindName("probe");
            var runs = Runs(block).ToList();
            var lines = runs.Select(r => Math.Round(r.Baseline, 1)).Distinct().Count();
            var clipped = string.Concat(runs.Select(r => r.Text)) != block.Text;
            // 最後一行的基線掉到元素自己的框外面了嗎（0.5 是捨入的餘裕）
            var outside = runs.Count > 0 && runs.Max(r => r.Baseline) > block.ActualHeight + 0.5;
            var desired = block.DesiredSize.Height;
            var actual = block.ActualHeight;
            window.Close();

            // --- XamlFit 的靜態規則 ---
            var dir = Path.Combine(Path.GetTempPath(), "xamlfit-vertical-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            bool said;
            try
            {
                File.WriteAllText(Path.Combine(dir, "Case.xaml"), c.Xaml);
                var scan = new XamlScanner(chrome,
                    new ScanOptions { DefaultFontFamily = "Segoe UI", DefaultFontSize = 12 }, fonts).Scan(dir);
                var budget = new BudgetAnalyzer(fonts, "Segoe UI").Analyze(scan, "vertical");
                var result = new CheckAnalyzer(fonts, "Segoe UI", marginPercent: 0)
                    .Analyze(scan, budget, [], pseudo: false);
                said = result.Findings.Any(f => f.Kind == FitKind.VerticalClip);
            }
            finally { Directory.Delete(dir, true); }

            var wrong = new List<string>();
            if (lines != c.Lines) wrong.Add($"WPF 排了 {lines} 行，真值寫 {c.Lines}");
            if (clipped != c.Clipped) wrong.Add($"WPF clipped={clipped}，真值寫 {c.Clipped}");
            if (said != c.WantsVerticalClip) wrong.Add($"XamlFit said={said}，期待 {c.WantsVerticalClip}");
            if (wrong.Count > 0) bad++;

            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{c.Name,-40} {lines,5} {desired,8:F2} {actual,8:F2} {(clipped ? "CLIP" : "-"),5} " +
                $"{(outside ? "OUTSIDE" : "-"),7} {(said ? "clip" : "-"),9}  " +
                $"{(wrong.Count == 0 ? "match" : "WRONG: " + string.Join("; ", wrong))}"));
        }
        return bad;
    }

    private static IEnumerable<VCase> Cases()
    {
        // ⚠ 每一個 Lines／Clipped 都是實量的，不是推的。改這些數字之前先跑一次看 WPF 現在說什麼。

        // 元素自己宣告高度 —— 現在的規則唯一看得到的形狀（語料 3824 個換行元素裡 91 個）
        yield return new("自己 Height=40，排 8 行",
            Win($"<TextBlock x:Name='probe' TextWrapping='Wrap' Height='40' VerticalAlignment='Top' Text='{Long}'/>"),
            Lines: 8, Clipped: false, WantsVerticalClip: true);

        yield return new("自己 MaxHeight=40，排 8 行",
            Win($"<TextBlock x:Name='probe' TextWrapping='Wrap' MaxHeight='40' VerticalAlignment='Top' Text='{Long}'/>"),
            Lines: 8, Clipped: false, WantsVerticalClip: true);

        // 唯一 WPF 真的會裁的形狀（語料裡 91 個宣告高度的有 35 個是這種）
        yield return new("Height=40 ＋ TextTrimming（真的裁）",
            Win($"<TextBlock x:Name='probe' TextWrapping='Wrap' Height='40' TextTrimming='CharacterEllipsis' VerticalAlignment='Top' Text='{Long}'/>"),
            Lines: 2, Clipped: true, WantsVerticalClip: true);

        // 高度夠 → 不該報。沒有這一案的話，「永遠報」也會全綠（憲法第 4 條）
        yield return new("自己 Height=400，排 8 行（放得下）",
            Win($"<TextBlock x:Name='probe' TextWrapping='Wrap' Height='400' VerticalAlignment='Top' Text='{Long}'/>"),
            Lines: 8, Clipped: false, WantsVerticalClip: false);

        yield return new("完全沒有上限（基準）",
            Win($"<TextBlock x:Name='probe' TextWrapping='Wrap' VerticalAlignment='Top' Text='{Long}'/>"),
            Lines: 8, Clipped: false, WantsVerticalClip: false);

        // ── 以下是現在**看不到**的形狀。真值寫 WantsVerticalClip: false，因為那是現況，
        //    不是因為那樣才對 —— 語料裡這種有 582 個，是宣告高度那 91 個的 6.4 倍。
        //    真要報它們得先走祖先，而那要先認得 ScrollViewer（語料裡 1377 個換行元素在它裡面，
        //    可以滾、本來就不該報）。所以這幾案在這裡的用途是**把漏看釘成已知**。
        yield return new("固定 Grid 列 40（元素自己沒宣告）",
            $"<Window {Ns}><Grid Width='200' Height='300'><Grid.RowDefinitions><RowDefinition Height='40'/>" +
            $"<RowDefinition/></Grid.RowDefinitions><TextBlock x:Name='probe' Grid.Row='0' TextWrapping='Wrap' " +
            $"Text='{Long}'/></Grid></Window>",
            Lines: 8, Clipped: false, WantsVerticalClip: false);

        yield return new("外面一個 Border Height=40",
            Win($"<Border Height='40' VerticalAlignment='Top'><TextBlock x:Name='probe' TextWrapping='Wrap' Text='{Long}'/></Border>"),
            Lines: 8, Clipped: false, WantsVerticalClip: false);

        // 會裁的祖先：字在螢幕上真的看不見，而兩邊都說不出話來
        yield return new("Border Height=40 ＋ ClipToBounds（看不見）",
            Win($"<Border Height='40' ClipToBounds='True' VerticalAlignment='Top'><TextBlock x:Name='probe' TextWrapping='Wrap' Text='{Long}'/></Border>"),
            Lines: 8, Clipped: false, WantsVerticalClip: false);

        // 可以滾 → 就算走了祖先也不該報。釘住它，免得以後加祖先走訪的人忘了這一類
        yield return new("ScrollViewer Height=40（可以滾）",
            Win($"<ScrollViewer Height='40' VerticalAlignment='Top'><TextBlock x:Name='probe' TextWrapping='Wrap' Text='{Long}'/></ScrollViewer>"),
            Lines: 8, Clipped: false, WantsVerticalClip: false);
    }

    private static string Win(string inner) => $"<Window {Ns}><Grid Width='200' Height='300'>{inner}</Grid></Window>";

    private sealed record GlyphBit(string Text, double Baseline);

    private static IEnumerable<GlyphBit> Runs(Visual visual)
    {
        if (VisualTreeHelper.GetDrawing(visual) is { } drawing)
            foreach (var r in FromDrawing(drawing)) yield return r;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
            if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                foreach (var r in Runs(child)) yield return r;
    }

    private static IEnumerable<GlyphBit> FromDrawing(Drawing drawing)
    {
        switch (drawing)
        {
            case DrawingGroup group:
                foreach (var child in group.Children)
                    foreach (var r in FromDrawing(child)) yield return r;
                break;
            case GlyphRunDrawing { GlyphRun: { } run }:
                yield return new GlyphBit(new string(run.Characters.ToArray()), run.BaselineOrigin.Y);
                break;
        }
    }
}
