using System.Globalization;
using XamlFit.Core.Fonts;
using XamlFit.Core.OpenType;

namespace XamlFit.Cli;

internal static class FontsCommand
{
    public static int Run(string[] args)
    {
        if (args.Length == 0) { Console.Error.WriteLine("usage: xamlfit fonts <export|list>"); return 2; }

        return args[0] switch
        {
            "export" => Export(args[1..]),
            "list" => List(args[1..]),
            _ => Fail($"unknown subcommand: fonts {Safe(args[0])}"),
        };
    }

    private static int Fail(string msg) { Console.Error.WriteLine(msg); return 2; }

    private static string Safe(string s) => XamlFit.Core.Report.CheckDiagnostics.ConsoleSafe(s);

    private static string QuoteFamily(string family) => $"\"{Safe(family)}\"";

    private static int Export(string[] args)
    {
        var sources = new List<string>();
        var families = new List<string>();
        var outPath = MetricsFile.DefaultFileName;
        var merge = false;
        var hinted = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--from":
                    if (i + 1 >= args.Length) return Fail("--from needs a path");
                    sources.Add(args[++i]); break;
                case "--family":
                    if (i + 1 >= args.Length) return Fail("--family needs a name");
                    families.Add(args[++i]); break;
                case "--out":
                    if (i + 1 >= args.Length) return Fail("--out needs a path");
                    outPath = args[++i]; break;
                case "--merge":
                    merge = true; break;
                case "--hinted":
                    hinted = true; break;
                default:
                    return Fail($"unknown argument: {Safe(args[i])}");
            }
        }

        // --out 的資料夾要先在：不替使用者建資料夾（打錯一個字就在別的地方長出一棵目錄樹），
        // 而且要在掃字型**之前**就擋 —— 系統字型目錄掃一次要好幾分鐘，掃完才說寫不進去是浪費。
        // ⚠ 2026-12-24 稽核之前：資料夾不在就默默建一個；路徑上有同名的檔案就是未處理例外、堆疊追蹤、exit 非 2。
        var outFull = Path.GetFullPath(outPath);
        // ⚠ 跟報告一樣，寫之前先問路徑上有沒有符號連結（2026-12-25 稽核 F21）：度量檔常寫在 checkout 裡
        if (XamlFit.Core.PathLinks.FirstLink(outPath) is { } outLink)
            return Fail($"cannot write {Safe(outPath)}: {Safe(outLink)} is a symbolic link — refusing to write through it");
        if (Directory.Exists(outFull)) return Fail($"--out is a directory, not a file: {Safe(outPath)}");
        var outDir = Path.GetDirectoryName(outFull);
        if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            return Fail($"cannot write {Safe(outPath)}: the folder {Safe(outDir)} does not exist (create it first)");

        if (sources.Count == 0)
        {
            var sys = SystemFontDirectory();
            if (sys is null)
                return Fail("no --from given and the system font directory could not be found; pass --from <dir>");
            sources.Add(sys);
            Console.Error.WriteLine($"no --from given, using {Safe(sys)}");
        }

        var files = new List<string>();
        foreach (var s in sources)
        {
            if (File.Exists(s)) { files.Add(s); continue; }
            if (Directory.Exists(s))
            {
                files.AddRange(Directory.EnumerateFiles(s, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)
                             || f.EndsWith(".ttc", StringComparison.OrdinalIgnoreCase)));
                continue;
            }
            return Fail($"not found: {Safe(s)}");
        }

        if (files.Count == 0) return Fail("no font files found");

        var wanted = new HashSet<string>(families.Select(f => f.Trim()), StringComparer.OrdinalIgnoreCase);
        var metrics = new List<FontMetrics>();
        var unreadable = 0;
        var hintSkipped = new List<string>();
        if (hinted && !OperatingSystem.IsWindows())
            return Fail("--hinted asks Windows GDI for hinted widths; run it on Windows");

        // 每支字型檔各自獨立（阿拉伯文、印度系文字的形狀表要跑幾十萬次替換規則），平行處理；結果照檔案順序放回去
        var perFile = new List<FontMetrics>?[files.Count];
        var debug = Environment.GetEnvironmentVariable("XAMLFIT_DEBUG") is not null;   // 印每支字型花的時間
        // GDI 的 hinting 寬度：哪支字型的形狀表算完就排進去，一支一支在另一條執行緒做，跟還在算的形狀表重疊（原本全部算完才開始，多 4 分鐘）。
        // 同時只做一支：同名字型同時註冊到 GDI，會選到別支檔案的字面
        var hintedPerFile = new List<FontMetrics>?[files.Count];
        var hintSkippedPerFile = new List<string>?[files.Count];
        using var gdiQueue = new System.Collections.Concurrent.BlockingCollection<int>();
        var gdiTask = hinted && OperatingSystem.IsWindows()
            ? Task.Run(() =>
            {
                foreach (var i in gdiQueue.GetConsumingEnumerable())
                {
                    // 這個 lambda 只在 Windows 上建立（見上面的三元運算子），但平台分析器
                    // 的判斷帶不進 lambda，所以在裡面再擋一次 —— 執行期走不到這一行。
                    if (!OperatingSystem.IsWindows()) continue;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var (withHints, skipped) = GdiHinting.Add(files[i], perFile[i]!);
                    (hintedPerFile[i], hintSkippedPerFile[i]) = ([.. withHints], [.. skipped]);
                    if (debug) Console.Error.WriteLine($"[time] {Path.GetFileName(files[i])} gdi {sw.Elapsed.TotalSeconds:F1}s");
                }
            })
            : null;
        // 掃過的每支字型的家族名（含沒匯出的）：讓解析時能照 WPF 把「Segoe UI Variable」拆成 Segoe UI + 字面名稱
        var installed = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // 沒給 --family 時預設不匯出的（授權只限 Microsoft 產品的 Segoe UI Variable）：記下來，最後說明
        var restrictedSkipped = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // --family 真的對到的那幾個：沒對到的要點名（打錯字、或這台機器沒裝），不然少一套字型看起來跟成功一樣
        var matchedWanted = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool Want(string family)
        {
            installed.TryAdd(family, true);
            if (wanted.Count > 0)
            {
                if (!wanted.Contains(family)) return false;
                matchedWanted.TryAdd(family, true);
                return true;
            }
            if (MetricsFile.IsRestrictedByDefault(family)) { restrictedSkipped.TryAdd(family, true); return false; }
            return true;
        }
        Parallel.For(0, files.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
        {
            var f = files[i];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // 先只讀名稱就知道要不要：沒在 --family 裡的字型不跑形狀表
            IReadOnlyList<FontMetrics> got;
            try { got = FontMetricsExtractor.FromFile(f, Want); }
            catch (Exception e) { if (Environment.GetEnvironmentVariable("XAMLFIT_DEBUG") is not null) Console.Error.WriteLine($"{Safe(f)}: {Safe(e.ToString())}"); return; }   // 一個資料夾裡有壞字型是常態，不要整批失敗

            foreach (var m in got) installed.TryAdd(m.Family, true);
            if (debug && got.Count > 0) Console.Error.WriteLine($"[time] {Path.GetFileName(f)} shapes {sw.Elapsed.TotalSeconds:F1}s");
            perFile[i] = [.. got];   // 已經在讀的時候篩過（可變字型的實例家族名 Segoe UI Variable Text 也算 --family "Segoe UI Variable"）
            if (gdiTask is not null && got.Count > 0) gdiQueue.Add(i);
        });
        gdiQueue.CompleteAdding();
        gdiTask?.Wait();
        for (var i = 0; i < files.Count; i++)
        {
            if (perFile[i] is not { } picked) { unreadable++; continue; }
            if (hintedPerFile[i] is { } withHints) picked = withHints;
            if (hintSkippedPerFile[i] is { } skipped) hintSkipped.AddRange(skipped);
            metrics.AddRange(picked);
        }

        // 沒對到任何字型檔的 --family（照使用者寫的順序）
        var unmatched = families.Select(f => f.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(f => !matchedWanted.ContainsKey(f)).ToList();

        if (metrics.Count == 0)
        {
            Console.Error.WriteLine($"no metrics extracted from {files.Count} file(s)" +
                (wanted.Count > 0 ? " matching --family" : ""));
            if (unmatched.Count > 0)
                Console.Error.WriteLine($"  no font file has the family name: {string.Join(", ", unmatched.Select(QuoteFamily))}");
            return 2;
        }

        // 同一個 family|weight|style|stretch 只留一份（系統字型目錄常有重複）
        var deduped = metrics
            .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(m => m.Ranges.Count).First())
            .ToList();

        if (merge && File.Exists(outPath))
        {
            try
            {
                var existingFile = MetricsFile.Load(outPath);
                foreach (var name in existingFile.InstalledFamilies ?? []) installed.TryAdd(name, true);
                var existing = existingFile.ToMetrics();
                var ids = new HashSet<string>(deduped.Select(m => m.Id), StringComparer.OrdinalIgnoreCase);
                deduped.AddRange(existing.Where(m => !ids.Contains(m.Id)));
            }
            catch (Exception ex)
            {
                // 既有的度量檔常是別人 commit 的：例外訊息會帶它的鍵，跟 fonts list 一樣逃掉（2026-12-25 稽核 F54）
                return Fail($"--merge: cannot read existing {Safe(outPath)}: {Safe(ex.Message)}");
            }
        }

        var file = MetricsFile.FromMetrics(deduped, ToolVersion(), DateOnly.FromDateTime(DateTime.Now));
        // 只記解析用得到的家族名，不整份記下這台機器裝了什麼（度量檔常進公開 repo）
        file.InstalledFamilies = MetricsFile.RelevantInstalledFamilies(installed.Keys, deduped.Select(m => m.Family));
        // 資料夾在上面已經確認過；寫不進去（唯讀、權限、磁碟滿）是 exit 2 加一句話，不是堆疊追蹤
        try { MetricsFile.Save(outPath, file.ToJson()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail($"cannot write {Safe(outPath)}: {Safe(ex.Message)}");
        }

        var bytes = new FileInfo(outPath).Length;
        Console.WriteLine($"wrote {Safe(outPath)}  ({deduped.Count} faces, " +
                          $"{deduped.Select(m => m.Family).Distinct(StringComparer.OrdinalIgnoreCase).Count()} families, " +
                          $"{bytes / 1024.0:F0} KB)");
        if (unreadable > 0) Console.WriteLine($"  skipped {unreadable} unreadable file(s)");
        // 部分對到：檔案照寫（對到的那幾套是真的），但沒對到的一定要說 —— 以前一個字都沒有、exit 0
        if (unmatched.Count > 0)
            Console.Error.WriteLine($"  not exported — no font file has the family name: {string.Join(", ", unmatched.Select(QuoteFamily))} " +
                                    "(check the spelling with the family name the font itself declares)");
        if (wanted.Count > 0)
        {
            // 回報 2 §1（ZeroCel）：--family 只挑了六套，沒帶 Segoe UI Symbol／Emoji，第一次 check 就撞到「✦ 量不到」。
            // WPF 補字會用到的字型（font-fallback.json 的目標）有裝、但沒匯出的，在這裡就先說
            var exported = new HashSet<string>(deduped.Select(m => m.Family), StringComparer.OrdinalIgnoreCase);
            var leftOut = XamlFit.Core.Fonts.FontFallback.Families
                .Where(f => installed.ContainsKey(f) && !exported.Contains(f))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var symbols = leftOut.Where(f => f is "Segoe UI Symbol" or "Segoe UI Emoji").ToList();
            var others = leftOut.Count - symbols.Count;
            if (leftOut.Count > 0)
                Console.WriteLine("  note: --family left out " +
                                  (symbols.Count > 0 ? $"{string.Join(" and ", symbols)} (WPF draws most symbols and emoji with them: ✦ ✕ ▾ …)" : "") +
                                  (symbols.Count > 0 && others > 0 ? " and " : "") +
                                  (others > 0 ? $"{others} other families WPF falls back to for scripts the listed families lack" : "") +
                                  "; characters drawn with a family that is not exported are not measurable — add --family for the ones your strings need");
        }
        if (hinted)
        {
            Console.WriteLine("  hinted widths for 8–48 px added from GDI (TextFormattingMode=\"Display\")");
            if (hintSkipped.Count > 0)
            {
                Console.WriteLine($"  {hintSkipped.Count} face(s) left without them (Display-mode text in them is not measurable):");
                foreach (var s in hintSkipped) Console.WriteLine($"    {Safe(s)}");
            }
        }
        if (!restrictedSkipped.IsEmpty)
            Console.WriteLine(
                $"  not exported: {string.Join(", ", restrictedSkipped.Keys.Order(StringComparer.OrdinalIgnoreCase))} — Microsoft's font FAQ says Segoe UI Variable " +
                "is not available for licensing or use outside Microsoft products. Name it in --family if you decide to export it anyway.");
        Console.WriteLine("  contains advance widths, kerning adjustments and the widths of shaped letters and clusters only — no glyph outlines, no font software");
        // 1.0 之前的授權項目還沒有答案（THIRD-PARTY-NOTICES.md）：commit 進公開 repo 之前要讓使用者知道
        Console.WriteLine("  the numbers are derived from fonts licensed to this machine; before committing the file to a public repository, " +
                          "read \"Font metrics and licensing\" in the README");
        return 0;
    }

    private static int List(string[] args)
    {
        // ⚠ 先讀完參數再找檔（2026-12-26 攻擊面分析 F203）：以前在讀參數之前就去目前的資料夾找，
        //   連 `fonts list --metrics X` 都會先碰到資料夾裡的度量檔 —— 而那一步會跟著連結走。
        string? given = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--metrics" && i + 1 < args.Length) { given = args[++i]; continue; }
            return Fail($"unknown argument: {Safe(args[i])}");
        }

        string path;
        if (given is not null)
        {
            // 跟 check／budget／screen 的 --metrics 同一條：在目前的資料夾或 checkout 裡、經過連結就不跟
            if (CommonOptions.LinkedInput(given, "--metrics", null) is { } linked) return Fail(linked);
            path = given;
        }
        else
        {
            // 自動找到的度量檔是 checkout 裡的檔：是符號連結就不跟（跟 CommonOptions.LoadFonts 同一個迴圈）。
            // 先問連結 —— MetricsFile.Find 用 File.Exists，那會跟著連結走
            foreach (var name in MetricsFile.FileNames)
                if (XamlFit.Core.PathLinks.IsLink(name))
                    return Fail($"{Safe(name)} is a symbolic link — refusing to follow it " +
                                "(a link in the checkout can point outside it); pass --metrics with the real file");
            path = MetricsFile.Find(".") ?? MetricsFile.DefaultFileName;
        }

        if (!File.Exists(path)) return Fail($"metrics file not found: {Safe(path)}");

        MetricsFile file;
        try { file = MetricsFile.Load(path); }
        catch (Exception ex) { return Fail($"cannot read {Safe(path)}: {Safe(ex.Message)}"); }

        // 度量檔裡的字串（產生者、日期、家族名、樣式）在 CI 上可能是 PR 帶進來的：逃掉再印
        Console.WriteLine($"{Safe(path)}  (schemaVersion {file.SchemaVersion}, generated by {Safe(file.GeneratedBy ?? "")} on {Safe(file.GeneratedOn ?? "")})");
        foreach (var g in file.Fonts.GroupBy(f => f.Family, StringComparer.OrdinalIgnoreCase)
                                    .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var faces = g.OrderBy(f => f.Weight).ThenBy(f => f.Style)
                         .Select(f => $"{f.Weight}{(f.Style == "Normal" ? "" : " " + Safe(f.Style))}");
            Console.WriteLine($"  {Safe(g.Key),-32} {string.Join(", ", faces)}");
        }
        Console.WriteLine($"  {file.Fonts.Count} faces total");
        return 0;
    }

    private static string? SystemFontDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
            return Directory.Exists(d) ? d : null;
        }
        foreach (var d in new[] { "/usr/share/fonts", "/Library/Fonts", "/System/Library/Fonts" })
            if (Directory.Exists(d)) return d;
        return null;
    }

    private static string ToolVersion() =>
        typeof(FontsCommand).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion is { } v
                ? (v.IndexOf('+') > 0 ? v[..v.IndexOf('+')] : v)
                : "0.0.0-dev";
}
