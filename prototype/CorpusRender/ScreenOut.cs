// 把量到的東西寫成共用畫面格式（XamlAudit 的 schemas/screen.schema.json 第 1 版）的 text 那一段。
//
// 為什麼在這支拋棄式工具裡做這件事：格式定稿的條件（XamlAudit 的 1.8）要**第二個獨立寫成的產出端**，
// 理由是「只有一個產出端的格式會長成那個產出端的形狀，分不出哪些欄位是真的通用、哪些只是它剛好方便」。
// 第一支是 XamlA11y 的 uiaoracle export-screen。這支符合 1.8 的兩個硬條件：獨立寫成（不同 repo、
// 為了不同目的 —— 驗證 XamlFit 在公開專案上的 finding 是真的）、而且自己就能從 WPF 專案匯出。
//
// ⚠ 做這件事查出來的第一件事，就是 1.8 第 2 條要查的那種事：
//
//   **這支工具原本填不出 clipped，而 clipped 是必填。**
//   它原本的「被裁」是 needed > visible（再用 FormattedText 算的 ink 右緣修一次）—— 那是**從寬度推論**，
//   而格式要的是觀測（XamlA11y 坑 86：溢出框外沒被切照樣要報，兩件事不一樣）。
//   所以這裡加了 DrawnRuns：走 VisualTreeHelper.GetDrawing 讀真的畫出來的 glyph。
//
//   這個技術跟第一支是同一招。那**不是**獨立性被打折，而是一個該寫下來的結論：
//   「要產出 text 那一段，就必須讀畫出來的 glyph」是格式刻意的性質，不是漏洞 ——
//   只會算寬度的產出端無法誠實地填這一段，而那正是格式想擋的（不然消費端得自己推論）。
//   獨立的部分在**量到的數字**：requiredWidth 這裡是 FormattedText 算的，第一支是加總 glyph 的字幅。
//   兩個會不一樣，而不一樣就是 1.8 第 3 條要逐筆比的東西。

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

internal static partial class Program
{
    /// <summary>畫出來的一段 glyph：哪個字型家族畫了哪幾個字、多寬、基線在哪。</summary>
    private sealed record Drawn(string Family, int Chars, string Text, double Width, double Baseline);

    /// <summary>
    /// 一個量測點寫成格式裡的一筆 text。回 null = 這一筆不交（理由由呼叫端記）。
    ///
    /// ⚠ 第一次拿這支跟第一支產出端（uiaoracle export-screen）對同一份固定案例時，這裡交了
    ///   兩筆不該交的（fixtures/text 的 runs 與 twotexts，第一支刻意不量）：
    ///   runs（一個 TextBlock 裡兩段字型不同的 Run）寫出了「Saveas」（空白掉了）配
    ///   Microsoft JhengHei UI（這台機器的系統預設，兩段 Run 都不是用它畫的）；
    ///   twotexts（一個按鈕裡兩個 TextBlock）只量了第一個，卻以整個控制項的名義交出去。
    ///   格式一個控制項只放一組字型值，挑一組就是替消費端做判斷（第 1.9 條：缺的那一段
    ///   代表「沒量」，那是誠實的答案）。所以下面兩道關都要在。
    /// </summary>
    private static JsonObject? TextSection(FrameworkElement owner, FrameworkElement text, double required, Window root)
    {
        var whole = TextOf(text);
        if (whole.Length == 0 || whole.Contains('\r') || whole.Contains('\n')) return null;   // 格式的 singleLineText 放不下斷行

        // 關一：這個控制項的字不只這一塊 → 整個控制項不量。
        if (TextElementsUnder(owner).Count != 1) return null;
        // 關二：這一塊的字是好幾段 Inline 拼出來的 → 字型值挑不出唯一的一組。
        if (text is TextBlock { Inlines.Count: > 1 }) return null;

        var runs = DrawnRuns(text);
        if (runs.Count == 0) return null;                    // 沒畫出東西：沒有東西可觀測

        // 被切掉 = 畫出來的字不等於整個字串。這是觀測，不是「需要的比看得見的寬」。
        var clipped = string.Concat(runs.Select(r => r.Text)) != whole;
        var lineCount = runs.Select(r => Math.Round(r.Baseline, 1)).Distinct().Count();

        // resolvedFontRuns 必須剛好切完整個字串（ScreenSchema.CheckFontRuns 用程式碼擋）。
        // 被裁的時候畫出來的是可見前綴加一個省略號，湊不滿 —— 關掉裁切與換行再量一次。
        // 被裁或換行的時候，畫出來的字湊不滿整個字串（裁掉的那一段、省略號不是字串裡的字）。
        // 關掉裁切與換行再渲染一次，只從那一次讀家族、字數與**單行需要多寬**。
        var full = runs;
        var singleLine = required;
        if (clipped || lineCount > 1)
        {
            if (text is not TextBlock block) return null;
            var (wasTrim, wasWrap) = (block.TextTrimming, block.TextWrapping);
            block.TextTrimming = TextTrimming.None;
            block.TextWrapping = TextWrapping.NoWrap;
            block.UpdateLayout();
            full = DrawnRuns(block);
            singleLine = NeededWidth(block);
            (block.TextTrimming, block.TextWrapping) = (wasTrim, wasWrap);
            block.UpdateLayout();
        }
        if (full.Sum(r => r.Chars) != whole.Length) return null;   // 湊不滿就不交：湊數就是替別人填答案

        var fontRuns = new JsonArray();
        foreach (var r in full) fontRuns.Add(new JsonObject { ["family"] = r.Family, ["utf16Length"] = r.Chars });

        return new JsonObject
        {
            ["text"] = whole,
            ["fontFamily"] = TextElement.GetFontFamily(text).Source,
            ["fontSize"] = Math.Round(TextElement.GetFontSize(text), 2),
            // 格式的 fontWeight 是數字（1~1000），不是 "Normal" 這種字樣 —— 寫字串消費端會回
            // 「invalid controls」，而那個訊息不會說是哪一格。
            ["fontWeight"] = TextElement.GetFontWeight(text).ToOpenTypeWeight(),
            ["resolvedFontRuns"] = fontRuns,
            // 這一格是這支工具獨立算的：FormattedText，不是加總 glyph 的字幅。
            //
            // ⚠ 換行的字要用**單行**的寬度。格式沒有寫明這一格是開著換行量還是關掉量
            //   —— 那是這次對照查出來的格式缺口（fixtures/text 的 wrapped：這支原本交
            //   最長那一行的 60.88，第一支交單行的 97.49，兩個都講得通）。選單行的三個理由：
            //   第一支已經這樣做；格式有 lineCount，消費端看得出來它換行了，不會把它當溢出；
            //   而 XamlFit 靜態算出來的也是單行的寬度，換行後最長那一行跟它對不起來。
            ["requiredWidth"] = Math.Round(singleLine, 4),
            // ⚠ **不是** CorpusRender 的 visible。那一格是「畫出來的字有多少沒被裁掉」
            //   （只看真的裁切：LayoutClip、ClipToBounds、ScrollContentPresenter），
            //   而格式的 actualWidth 是「這段字有多少空間可用」。fixtures/text 的 cut 兩者差
            //   37 px：TextTrimming 不是裁切，WPF 是把字縮短，所以 visible 等於需要的寬度。
            //   八格裡有五格兩者剛好一樣 —— 對錯了也看不出來，所以一定要分開算。
            ["actualWidth"] = Math.Round(AvailableWidth(text, root), 4),
            ["actualHeight"] = Math.Round(text.ActualHeight, 4),
            // actualWidth 真正的垂直對應物。actualHeight **不是** —— 那是文字自己排出來多高
            // （行數 × 行高 恆等於它），所以拿那兩個相減永遠是 0。
            // ⚠ 這裡是**第二支**產出端，寫法跟第一支（XamlA11y 的 TextCapture）刻意不同：
            //   那支用 Rect 交集、寬高走同一趟；這支是逐軸算左右／上下邊界，而「沒排版的祖先
            //   跳過」那道門（ActualWidth <= 0）本來就是逐軸的，合成一趟要兩套門檻。
            //   兩支的答案由 XamlAudit 的共用樣本對帳，不是靠寫法一樣。
            ["availableHeight"] = Math.Round(AvailableHeight(text, root), 4),
            ["lineCount"] = lineCount,
            ["clipped"] = clipped,
        };
    }

    /// <summary>走視覺樹上真的畫出來的 GlyphRunDrawing。</summary>
    private static List<Drawn> DrawnRuns(Visual visual)
    {
        var found = new List<Drawn>();
        void Walk(Drawing? d)
        {
            switch (d)
            {
                case DrawingGroup g:
                    foreach (var child in g.Children) Walk(child);
                    break;
                case GlyphRunDrawing { GlyphRun: { } run }:
                    var family = run.GlyphTypeface.FamilyNames.TryGetValue(CultureInfo.GetCultureInfo("en-us"), out var en)
                        ? en : run.GlyphTypeface.FamilyNames.Values.FirstOrDefault() ?? "?";
                    var chars = run.Characters is { Count: > 0 } c ? new string([.. c]) : "";
                    found.Add(new Drawn(family, chars.Length, chars, run.AdvanceWidths?.Sum() ?? 0, run.BaselineOrigin.Y));
                    break;
            }
        }
        Walk(VisualTreeHelper.GetDrawing(visual));
        foreach (var child in Children(visual)) found.AddRange(DrawnRuns(child));
        return found;
    }

    private static IEnumerable<Visual> Children(Visual v)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(v); i++)
            if (VisualTreeHelper.GetChild(v, i) is Visual child) yield return child;
    }

    /// <summary>這一段字有多少空間可用：一路往上取每一層版面框的交集（XamlA11y 坑 87 同一條）。</summary>
    private static double AvailableWidth(FrameworkElement probe, Window root)
    {
        double left = double.NegativeInfinity, right = double.PositiveInfinity;
        for (DependencyObject? cur = probe; cur is not null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is not FrameworkElement fe || fe.ActualWidth <= 0) continue;
            // 元素自己可能比框寬（溢出去了），所以要照「框在哪」算，不是照它回報多寬。
            var originX = ReferenceEquals(fe, probe) ? 0 : probe.TransformToAncestor(fe).Transform(new Point(0, 0)).X;
            left = Math.Max(left, -originX);
            right = Math.Min(right, -originX + fe.ActualWidth);
            if (ReferenceEquals(fe, root)) break;
        }
        return double.IsInfinity(left) || double.IsInfinity(right) ? 0 : Math.Max(0, right - left);
    }

    /// <summary>
    /// 螢幕上這段字真正看得到多高：<see cref="AvailableWidth"/> 的垂直鏡像，逐字對照著寫。
    /// ⚠ 兩個函式刻意**不**合成一趟：那道「沒排版的祖先跳過」的門是逐軸的
    /// （寬 0 與高 0 是兩件事），合起來要帶兩套門檻，反而比兩個鏡像函式難讀。
    /// 改其中一個就要改另一個 —— 漂開的話寬與高會建立在不同的祖先集合上，而那種不一致沒有東西會紅。
    /// </summary>
    private static double AvailableHeight(FrameworkElement probe, Window root)
    {
        double top = double.NegativeInfinity, bottom = double.PositiveInfinity;
        for (DependencyObject? cur = probe; cur is not null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is not FrameworkElement fe || fe.ActualHeight <= 0) continue;
            // 元素自己可能比框高（溢出去了），所以要照「框在哪」算，不是照它回報多高。
            var originY = ReferenceEquals(fe, probe) ? 0 : probe.TransformToAncestor(fe).Transform(new Point(0, 0)).Y;
            top = Math.Max(top, -originY);
            bottom = Math.Min(bottom, -originY + fe.ActualHeight);
            if (ReferenceEquals(fe, root)) break;
        }
        return double.IsInfinity(top) || double.IsInfinity(bottom) ? 0 : Math.Max(0, bottom - top);
    }

    /// <summary>這個控制項底下畫出字的元素有幾塊。</summary>
    private static List<FrameworkElement> TextElementsUnder(DependencyObject owner)
    {
        var found = new List<FrameworkElement>();
        void Walk(DependencyObject d)
        {
            if (d is FrameworkElement fe and (TextBlock or AccessText) && TextOf(fe).Length > 0) found.Add(fe);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(owner);
        return found;
    }

    /// <summary>combination.scenario 也照 nodeId 的字樣：檔名裡的其他字元換成減號。</summary>
    private static string ScenarioName(string windowPath)
    {
        var name = Path.GetFileNameWithoutExtension(windowPath);
        var cleaned = new string([.. name.Select(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-' ? ch : '-')]);
        cleaned = cleaned.TrimStart('.', '_', '-');
        return cleaned.Length == 0 ? "screen" : cleaned[..Math.Min(80, cleaned.Length)];
    }

    /// <summary>
    /// 格式的 nodeId：^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$。
    /// 這支工具自己補上去的探針名（__probeNNN）不合格式，也不是專案的名字 —— 退回行號。
    /// </summary>
    private static string NodeId(string? name, int line)
    {
        name ??= "";
        return name.Length > 0 && name.Length <= 80
            && char.IsAsciiLetterOrDigit(name[0])
            && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-')
            ? name
            : "line" + line.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// 寫出整份畫面檔。ids 是量測順序，重複的 id 只留第一筆（格式的 controls 是集合）。
    ///
    /// ⚠ combination 的八格**全部必填**（platform、language、theme、size、scenario、
    ///   controlState、scale、translationMode）。第一版只寫了 screen 與 theme，消費端回
    ///   「cannot read screen data: invalid combination」就停住 —— 沒有進到任何一條規則。
    ///   而且比對用的鍵是 `scenario`，不是 `screen`（格式裡沒有 screen 這一格）。
    /// </summary>
    private static void WriteScreen(string path, string scenario, string language, Window window,
        IReadOnlyList<(string Id, JsonObject Text)> measured, IReadOnlyList<string> inputs, string root)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var controls = new JsonArray();
        foreach (var (id, text) in measured)
            if (seen.Add(id))
                controls.Add(new JsonObject { ["id"] = id, ["text"] = text });

        var files = new JsonArray();
        foreach (var file in inputs)
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            using var stream = File.OpenRead(file);
            files.Add(new JsonObject { ["path"] = rel, ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(stream)) });
        }

        var screen = new JsonObject
        {
            ["screenFormatVersion"] = 1,
            ["runId"] = Guid.NewGuid().ToString("N"),
            ["combination"] = new JsonObject
            {
                ["platform"] = "windows",
                ["language"] = language,
                // 這支不換佈景、不改控制項狀態、不縮放，而且畫的是語料裡真的譯文。
                // 寫實話：沒有一格是「隨便填」的。
                ["theme"] = "default",
                ["size"] = new JsonObject
                {
                    ["width"] = Math.Round(window.ActualWidth, 2),
                    ["height"] = Math.Round(window.ActualHeight, 2),
                },
                ["scenario"] = scenario,
                ["controlState"] = "default",
                ["scale"] = Math.Round(VisualTreeHelper.GetDpi(window).DpiScaleX, 4),
                ["translationMode"] = "real",
            },
            ["fingerprint"] = new JsonObject
            {
                // 這支不讀 git：語料的資料夾不是 repo。全零表示「沒有 commit 可以聲明」。
                ["appCommit"] = new string('0', 40),
                ["exporterVersion"] = "0.1.0-corpusrender",
                ["inputs"] = files,
                ["tools"] = new JsonObject
                {
                    ["XamlContrast"] = new JsonObject { ["version"] = "1.11.1", ["dirty"] = false },
                    ["XamlKeys"] = new JsonObject { ["version"] = "0.4.1", ["dirty"] = false },
                    ["XamlFit"] = new JsonObject { ["version"] = "0.13.1", ["dirty"] = false },
                    ["XamlA11y"] = new JsonObject { ["version"] = "0.1.0", ["dirty"] = false },
                },
            },
            ["controls"] = controls,
        };

        File.WriteAllText(path, screen.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
        Console.WriteLine($"  screen written: {controls.Count} control(s) with a text section -> {path}");
    }
}
