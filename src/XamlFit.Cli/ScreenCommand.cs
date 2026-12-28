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
            Console.Error.WriteLine($"{how} reads measured data, not a project directory: {CheckDiagnostics.ConsoleSafe(opts.Root)}");
            return 2;
        }
        if (opts.ScreenPaths.Count == 0) { Console.Error.WriteLine($"{how} needs at least one --screen <file>"); return 2; }
        if (opts.ExpectFingerprintPath is null) { Console.Error.WriteLine($"{how} needs --expect-fingerprint <file>"); return 2; }
        if (opts.ExpectationsPath is null) { Console.Error.WriteLine($"{how} needs --expectations <file>"); return 2; }

        // 同一個檔案給兩次會讓每一筆判定算兩遍，而摘要的數字看起來只是「比較多」。
        var duplicate = opts.ScreenPaths.GroupBy(p => Path.GetFullPath(p), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) { Console.Error.WriteLine($"the same screen file was given twice: {CheckDiagnostics.ConsoleSafe(duplicate.First())}"); return 2; }

        // 情境清單是版控裡的檔，紀錄與指紋也可能在 checkout 裡：經過符號連結就不跟（2026-12-26 攻擊面分析 F204）。
        // 先問連結、再開檔 —— File.OpenRead 會跟著連結走（指向 /dev/zero 吃光記憶體、指向 UNC 就連出去）
        foreach (var (input, flag) in opts.ScreenPaths.Select(p => (p, "--screen"))
                     .Append((opts.ExpectFingerprintPath, "--expect-fingerprint"))
                     .Append((opts.ExpectationsPath, "--expectations")))
            if (CommonOptions.LinkedInput(input, flag, null) is { } linked) { Console.Error.WriteLine(linked); return 2; }

        // 三份輸入各自讀、各自講是哪一份壞了 —— 以前全部說「cannot read screen data」，
        // 情境清單寫錯的人會去查畫面資料（2026-12-24 稽核）。三種都是輸入錯誤（exit 2，共用格式 1.7）。
        // ⚠ 不是 exit 3：exit 3 的意思是「量測不可信」，而這裡連資料都還沒進來。
        static bool Unreadable(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException;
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
        }
        catch (Exception e) when (Unreadable(e))
        {
            Console.Error.WriteLine($"cannot read screen data: {CheckDiagnostics.ConsoleSafe(e.Message)}");
            return 2;
        }
        try
        {
            using var fingerprint = File.OpenRead(opts.ExpectFingerprintPath);
            expected = ScreenRecording.ReadFingerprint(fingerprint);
        }
        catch (Exception e) when (Unreadable(e))
        {
            Console.Error.WriteLine($"cannot read the expected fingerprint {CheckDiagnostics.ConsoleSafe(opts.ExpectFingerprintPath)}: {CheckDiagnostics.ConsoleSafe(e.Message)}");
            return 2;
        }
        try
        {
            using var expectations = File.OpenRead(opts.ExpectationsPath);
            policy = ScenarioPolicy.Read(expectations);
        }
        catch (Exception e) when (Unreadable(e))
        {
            Console.Error.WriteLine($"cannot read the scenario list {CheckDiagnostics.ConsoleSafe(opts.ExpectationsPath)}: {CheckDiagnostics.ConsoleSafe(e.Message)}");
            return 2;
        }

        // 清單點名的規則這個版本給不出來 —— 清單與工具版本對不上，是輸入錯誤（exit 2，上游 scenario.schema.json）。
        // ⚠ 不要降級成警告：清單要的那條規則沒判，而這支照樣 exit 0 的話，四支合起來的報告就少一條判定、看不出少了哪一條。
        if (policy.UnsupportedRules() is { Count: > 0 } unsupported)
        {
            Console.Error.WriteLine(
                $"the scenario list asks {ScenarioPolicy.ToolName} for rule(s) this version does not have: " +
                string.Join(", ", unsupported.Select(CheckDiagnostics.ConsoleSafe)) + $" (this version has {ScenarioPolicy.RuleName})");
            return 2;
        }

        // 清單與畫面資料講的不是同一個情境 —— 檔案都讀得起來，但配錯了對。
        // ⚠ exit 2 不是 exit 3（以前是 3）：不是「量到的不可信」，是「你給錯檔了」（上游綱要：
        //   「A screen whose scenario does not match this list is a usage error, not a failure」）。
        //   排在指紋前面：輸入錯誤先講，不然配錯檔的人會先看到一句「指紋對不上」而去查錯地方。
        var otherScenario = screens.FirstOrDefault(s => s.Combination.Scenario != policy.Scenario);
        if (otherScenario is not null)
        {
            Console.Error.WriteLine(
                $"{CheckDiagnostics.ConsoleSafe(otherScenario.Path)} records scenario '{CheckDiagnostics.ConsoleSafe(otherScenario.Combination.Scenario)}', " +
                $"but {CheckDiagnostics.ConsoleSafe(opts.ExpectationsPath)} is the scenario list for '{CheckDiagnostics.ConsoleSafe(policy.Scenario)}'");
            return 2;
        }

        // 指紋對不上 → exit 3。這是整個入口能不能說話的前提：對不上的時候，數字變了說不出是
        // 工具改了還是被稽核的 App 改了（憲法第 1 條、XamlContrast 1.6 的教訓）。
        var mismatched = screens.FirstOrDefault(s => !s.Fingerprint.Matches(expected));
        if (mismatched is not null)
        {
            Console.Error.WriteLine(opts.Lang.Note("result not trustworthy: the screen data does not match the expected fingerprint " +
                $"({CheckDiagnostics.ConsoleSafe(mismatched.Path)})"));
            return 3;
        }

        // 必要控制項少交 → exit 3。**這是整份情境清單最重要的一格**（上游綱要：「the only thing standing between
        // a short recording and a green run」）。匯出端自己決定交幾個控制項，少交一個，這支只會看到更少的格子 ——
        // 而判定率反而**上升**（綱要的實測：少一個控制項，50.0% → 66.7%）。
        // ⚠ 2026-12-24 稽核之前這支讀了 requiredControls 卻從來沒用：清單要 save 與 cancel、紀錄只有 save，exit 0。
        //   XamlContrast、XamlKeys 早就是 exit 3，XamlA11y 拿它判 task-node-unreachable。
        foreach (var screen in screens)
        {
            var missing = policy.MissingFrom(screen.Controls.Select(c => c.Id));
            if (missing.Count == 0) continue;
            Console.Error.WriteLine(opts.Lang.Note(
                $"result not trustworthy: {CheckDiagnostics.ConsoleSafe(screen.Path)} is missing {missing.Count} control(s) that the scenario list requires: " +
                CheckDiagnostics.ConsoleSafe(string.Join(", ", missing))));
            return 3;
        }

        var fonts = CommonOptions.LoadFonts(opts, out var fontError);
        if (fontError is not null) { Console.Error.WriteLine(fontError); return 2; }

        var result = TextFitAudit.Run(screens, policy, fonts, opts.TolerancePx);
        Print(result, policy, opts);
        return Decide(result, opts.Lang);
    }

    private static void Print(MeasuredFitResult result, ScenarioPolicy policy, CommonOptions opts)
    {
        var L = opts.Lang;
        Console.WriteLine(L.Note($"xamlfit screen — {result.Themes.Count} theme(s) recorded ({CheckDiagnostics.ConsoleSafe(string.Join(", ", result.Themes))})"));
        // ⚠ 清單沒點名任何必要控制項時一定要說出來：上面那道「少交 → exit 3」在守的就是它，空的就什麼都沒守
        //   （上游允許空陣列，所以不是錯；照 XamlKeys 的做法講一句）。
        Console.WriteLine(policy.RequiredControls.Count == 0
            ? L.Note($"scenario: {CheckDiagnostics.ConsoleSafe(policy.Scenario)}  (the list names no required controls, so nothing here checks for a short recording)")
            : L.Note($"scenario: {CheckDiagnostics.ConsoleSafe(policy.Scenario)}  ({policy.RequiredControls.Count} required control(s) present in every recording)"));
        Console.WriteLine(L.Note($"measured text: {result.Decided} decided, {result.Gaps.Count} not measured"));

        foreach (var v in result.Violations)
        {
            var overflow = v.Kind == MeasuredFitKind.TextWrapped
                ? L.Note($"  {v.Lines} line(s), but the scenario list says this control is single-line")
                : v.OverflowPx is { } px ? L.Note($"  needs {v.NeedsPx:F2} has {v.ActualWidth:F2} (over by {px:F2})") : L.Note("  multi-line");
            Console.WriteLine($"  !! FAIL {TextFitAudit.KindSlug(v.Kind)}  [{CheckDiagnostics.ConsoleSafe(v.Screen)}] {CheckDiagnostics.ConsoleSafe(v.ControlId)}  {CheckDiagnostics.ConsoleSafe(v.Text)}");
            Console.WriteLine($"     {overflow}");
        }

        foreach (var v in result.HeightViolations)
        {
            Console.WriteLine($"  !! FAIL text-taller-than-visible  [{CheckDiagnostics.ConsoleSafe(v.Screen)}] {CheckDiagnostics.ConsoleSafe(v.ControlId)}  {CheckDiagnostics.ConsoleSafe(v.Text)}");
            Console.WriteLine(L.Note($"     {v.LineCount} line(s) {v.TextHeightPx:F2} tall, only {v.AvailableHeightPx:F2} visible (beyond by {v.BeyondPx:F2})"));
        }

        foreach (var d in result.Disagreements)
        {
            Console.WriteLine($"  ?? measurement-disagrees  [{CheckDiagnostics.ConsoleSafe(d.Screen)}] {CheckDiagnostics.ConsoleSafe(d.ControlId)}  {CheckDiagnostics.ConsoleSafe(d.Text)}");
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
        // 沒有字的控制項不進分母，但一定要說出來：拿掉而不講，就是把沒看的東西藏起來。
        if (result.Textless > 0)
            Console.WriteLine(L.Note($"left out: {result.Textless} control(s) with no text (colour swatches, sliders, image-only)"));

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
