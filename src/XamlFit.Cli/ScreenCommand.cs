using System.Text.Json;
using XamlFit.Core.Measured;
using XamlFit.Core.Report;

namespace XamlFit.Cli;

/// <summary>
/// 第二個入口：讀別人的測試匯出的畫面量測，判文字有沒有被切掉、有沒有溢出。
///
/// **這支工具自己還是不跑 App**（憲法第 1 條）。界線在「誰去跑」，不在「資料從哪來」。
///
/// ⚠ 退出碼的順序跟 <see cref="CheckCommand"/> 一樣，而且不可以調：輸入錯誤 → 結果不可信 → 有違規。
///   只看到三成就說沒問題是謊報健康。
/// </summary>
internal static class ScreenCommand
{
    public static int Run(string[] args)
    {
        // ⚠ 使用者可能是打 `xamlfit screen --screen …`，也可能是打 `xamlfit --screen …`（四件套
        //   共同的寫法）。訊息裡要回他**打過的那個字** —— 說 "screen needs …" 給一個沒打過
        //   screen 的人看，他會去找那個子指令在哪裡拼錯了。
        var how = args.Length > 0 && args[0] == "--screen" ? "--screen" : "screen";
        var opts = CommonOptions.Parse(args, out var error);
        error ??= opts.UnsupportedFlag(how, "--screen", "--expect-fingerprint", "--expectations",
            "--tolerance", "--metrics", "--fail-on", "--lang");
        if (error is not null) { Console.Error.WriteLine(error); return 2; }

        if (opts.Root is not null)
        {
            Console.Error.WriteLine($"{how} reads measured data, not a project directory: {opts.Root}");
            return 2;
        }
        if (opts.ScreenPaths.Count == 0) { Console.Error.WriteLine($"{how} needs at least one --screen <file>"); return 2; }
        if (opts.ExpectFingerprintPath is null) { Console.Error.WriteLine($"{how} needs --expect-fingerprint <file>"); return 2; }
        if (opts.ExpectationsPath is null) { Console.Error.WriteLine($"{how} needs --expectations <file>"); return 2; }

        // 同一個檔案給兩次會讓每一筆判定算兩遍，而摘要的數字看起來只是「比較多」。
        var duplicate = opts.ScreenPaths.GroupBy(p => Path.GetFullPath(p), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) { Console.Error.WriteLine($"the same screen file was given twice: {duplicate.First()}"); return 2; }

        List<ScreenRecording> screens;
        ScreenFingerprint expected;
        ScenarioPolicy policy;
        try
        {
            screens = [.. opts.ScreenPaths.Select(path =>
            {
                using var input = File.OpenRead(path);
                return ScreenRecording.Read(input, path);
            })];
            using var fingerprint = File.OpenRead(opts.ExpectFingerprintPath);
            expected = ScreenRecording.ReadFingerprint(fingerprint);
            using var expectations = File.OpenRead(opts.ExpectationsPath);
            policy = ScenarioPolicy.Read(expectations);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            // 讀不到、壞掉、版本讀不懂、已知欄位無效 → 輸入錯誤（exit 2，共用格式 1.7）。
            // ⚠ 不是 exit 3：exit 3 的意思是「量測不可信」，而這裡連資料都還沒進來。
            Console.Error.WriteLine($"cannot read screen data: {e.Message}");
            return 2;
        }

        // 指紋對不上 → exit 3。這是整個入口能不能說話的前提：對不上的時候，數字變了說不出是
        // 工具改了還是被稽核的 App 改了（憲法第 1 條、XamlContrast 1.6 的教訓）。
        var mismatched = screens.FirstOrDefault(s => !s.Fingerprint.Matches(expected));
        if (mismatched is not null)
        {
            Console.Error.WriteLine(opts.Lang.Note("result not trustworthy: the screen data does not match the expected fingerprint " +
                $"({mismatched.Path})"));
            return 3;
        }

        var scenarios = screens.Where(s => s.Combination.Scenario != policy.Scenario).ToList();
        if (scenarios.Count > 0)
        {
            Console.Error.WriteLine(opts.Lang.Note("result not trustworthy: the scenario list is for " +
                $"'{policy.Scenario}' but the screen data is for '{scenarios[0].Combination.Scenario}'"));
            return 3;
        }

        var fonts = CommonOptions.LoadFonts(opts, out var fontError);
        if (fontError is not null) { Console.Error.WriteLine(fontError); return 2; }

        var result = TextFitAudit.Run(screens, policy, fonts, opts.TolerancePx);
        Print(result, opts);
        return Decide(result, opts.Lang);
    }

    private static void Print(MeasuredFitResult result, CommonOptions opts)
    {
        var L = opts.Lang;
        Console.WriteLine(L.Note($"xamlfit screen — {result.Themes.Count} theme(s) recorded ({string.Join(", ", result.Themes)})"));
        Console.WriteLine(L.Note($"measured text: {result.Decided} decided, {result.Gaps.Count} not measured"));

        foreach (var v in result.Violations)
        {
            var overflow = v.OverflowPx is { } px ? L.Note($"  needs {v.NeedsPx:F2} has {v.ActualWidth:F2} (over by {px:F2})") : L.Note("  multi-line");
            Console.WriteLine($"  !! FAIL {TextFitAudit.KindSlug(v.Kind)}  [{v.Screen}] {v.ControlId}  {CheckDiagnostics.ConsoleSafe(v.Text)}");
            Console.WriteLine($"     {overflow}");
        }

        foreach (var v in result.HeightViolations)
        {
            Console.WriteLine($"  !! FAIL text-taller-than-visible  [{v.Screen}] {v.ControlId}  {CheckDiagnostics.ConsoleSafe(v.Text)}");
            Console.WriteLine(L.Note($"     {v.LineCount} line(s) {v.TextHeightPx:F2} tall, only {v.AvailableHeightPx:F2} visible (beyond by {v.BeyondPx:F2})"));
        }

        foreach (var d in result.Disagreements)
        {
            Console.WriteLine($"  ?? measurement-disagrees  [{d.Screen}] {d.ControlId}  {CheckDiagnostics.ConsoleSafe(d.Text)}");
            Console.WriteLine(L.Note($"     exporter says {d.ExporterWidth}, this tool measures {d.RecomputedWidth} " +
                $"(differs by {d.DifferencePx}, tolerance {d.TolerancePx})"));
        }

        if (result.AcceptedEllipsis.Count > 0)
            Console.WriteLine(L.Note($"  clipped but allowed by the scenario list: {result.AcceptedEllipsis.Count}"));

        if (result.Gaps.Count > 0)
        {
            Console.WriteLine(L.Note("  not measured:"));
            foreach (var reason in Enum.GetValues<FitGapReason>())
                if (result.CountOf(reason) is var count and > 0)
                    Console.WriteLine($"    {TextFitAudit.ReasonSlug(reason),-20} {count}");
        }

        Console.WriteLine(L.Note($"decided: {result.CoveragePercent}% of the recorded text slots " +
            $"({result.Decided} of {result.Decided + result.Gaps.Count})"));

        // ⚠ --fail-on 在這個入口沒有作用，而且是刻意的：這裡只有兩種違規，兩種都是**觀測到的事實**
        //   （真的被切掉、真的比框寬），沒有 warn 這一級可以降。假裝有一個會讓使用者以為調得動。
        if (opts.FailOn == "warn")
            Console.WriteLine(L.Note("note: --fail-on has no effect here — every finding of this entry is an observed fact"));
    }

    private static int Decide(MeasuredFitResult result, Lang L)
    {
        // 順序照 CheckCommand.DecideExit：不可信排在有沒有 finding 前面。
        if (result.Disagreements.Count > 0)
        {
            Console.Error.WriteLine(L.Note($"result not trustworthy: {result.Disagreements.Count} control(s) where this tool's own " +
                "measurement disagrees with the exporter's"));
            return 3;
        }
        if (result.Decided == 0)
        {
            Console.Error.WriteLine(L.Note("result not trustworthy: nothing was decided — no control carried a text measurement " +
                "that the scenario list declares a policy for"));
            return 3;
        }
        return result.Violations.Count + result.HeightViolations.Count > 0 ? 1 : 0;
    }
}
