using XamlFit.Core.Analysis;
using XamlFit.Core.Report;

namespace XamlFit.Cli;

internal static class ResourcesCommand
{
    public static int Run(string[] args)
    {
        var opts = CommonOptions.Parse(args, out var error);
        error ??= opts.UnsupportedFlag("resources", "--resx", "--culture", "--config", "--fail-on", "--lang", "--exclude");
        if (error is not null) { Console.Error.WriteLine(error); return 2; }
        if (opts.Root is null) { Console.Error.WriteLine("resources needs a root directory"); return 2; }
        if (CommonOptions.LinkedDirectory(opts.Root, "root") is { } linkedRoot) { Console.Error.WriteLine(linkedRoot); return 2; }
        if (!Directory.Exists(opts.Root)) { Console.Error.WriteLine($"not a directory: {CheckDiagnostics.ConsoleSafe(opts.Root)}"); return 2; }
        if (CommonOptions.ApplyConfig(opts) is var configCode and not 0) return configCode;
        foreach (var dir in opts.ResxDirs)
            if (CommonOptions.LinkedDirectory(dir, "--resx directory") is { } linkedResx) { Console.Error.WriteLine(linkedResx); return 2; }

        var audit = ResourceAudit.Analyze(opts.Root, opts.ResxDirs.Count == 0 ? [opts.Root] : opts.ResxDirs, opts.Cultures,
            opts.Exclude);
        // ⚠ 這一段印的每一格都來自 .resx（檔名、鍵、語言碼、譯文）—— 不可信的輸入。
        //   2026-12-24 稽核之前原樣印出：一個叫 ##vso[task.setvariable …] 的鍵就能改 Azure Pipelines 後面步驟的變數。
        foreach (var problem in audit.InputErrors)
            Console.Error.WriteLine($"input error: {CheckDiagnostics.ConsoleSafe(problem)}");
        foreach (var problem in audit.Incomplete)
            Console.Error.WriteLine($"result not trustworthy: {CheckDiagnostics.ConsoleSafe(problem)}");

        var gate = opts.FailOn == "warn" ? FitSeverity.Warn : FitSeverity.Fail;
        Console.WriteLine(opts.Lang.Note($"xamlfit resources — {audit.ComparedTables} translated .resx table(s) compared"));
        foreach (var finding in audit.Findings)
        {
            Console.WriteLine($"  {FitFinding.SeveritySlug(finding.Severity)} {FitFinding.KindSlug(finding.Kind)} " +
                $"[{CheckDiagnostics.ConsoleSafe(finding.Culture)}] {CheckDiagnostics.ConsoleSafe(finding.Site)}  {CheckDiagnostics.ConsoleSafe(finding.Key)}");
            Console.WriteLine($"       {CheckDiagnostics.ConsoleSafe(opts.Lang.Message(finding.Warning ?? ""))}");
        }

        var gated = audit.Findings.Count(f => f.Severity >= gate);
        Console.WriteLine(opts.Lang.Note($"{gated} finding(s) at or above '{opts.FailOn}'"));
        if (audit.InputErrors.Count > 0) return 2;
        if (audit.Incomplete.Count > 0) return 3;
        return gated > 0 ? 1 : 0;
    }
}
