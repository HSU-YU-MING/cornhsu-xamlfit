using XamlFit.Core.Analysis;

namespace XamlFit.Cli;

internal static class ResourcesCommand
{
    public static int Run(string[] args)
    {
        var opts = CommonOptions.Parse(args, out var error);
        error ??= opts.UnsupportedFlag("resources", "--resx", "--culture", "--config", "--fail-on", "--lang");
        if (error is not null) { Console.Error.WriteLine(error); return 2; }
        if (opts.Root is null) { Console.Error.WriteLine("resources needs a root directory"); return 2; }
        if (!Directory.Exists(opts.Root)) { Console.Error.WriteLine($"not a directory: {opts.Root}"); return 2; }
        if (CommonOptions.ApplyConfig(opts) is var configCode and not 0) return configCode;

        var audit = ResourceAudit.Analyze(opts.Root, opts.ResxDirs.Count == 0 ? [opts.Root] : opts.ResxDirs, opts.Cultures);
        foreach (var problem in audit.InputErrors)
            Console.Error.WriteLine($"input error: {problem}");
        foreach (var problem in audit.Incomplete)
            Console.Error.WriteLine($"result not trustworthy: {problem}");

        var gate = opts.FailOn == "warn" ? FitSeverity.Warn : FitSeverity.Fail;
        Console.WriteLine(opts.Lang.Note($"xamlfit resources — {audit.ComparedTables} translated .resx table(s) compared"));
        foreach (var finding in audit.Findings)
        {
            Console.WriteLine($"  {FitFinding.SeveritySlug(finding.Severity)} {FitFinding.KindSlug(finding.Kind)} " +
                $"[{finding.Culture}] {finding.Site}  {finding.Key}");
            Console.WriteLine($"       {opts.Lang.Message(finding.Warning ?? "")}");
        }

        var gated = audit.Findings.Count(f => f.Severity >= gate);
        Console.WriteLine(opts.Lang.Note($"{gated} finding(s) at or above '{opts.FailOn}'"));
        if (audit.InputErrors.Count > 0) return 2;
        if (audit.Incomplete.Count > 0) return 3;
        return gated > 0 ? 1 : 0;
    }
}
