using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using XamlFit.Core.Analysis;
using XamlFit.Core.Report;

namespace XamlFit.Tests;

/// <summary>
/// action.yml 把 finding 的 root 相對路徑補成 repo 路徑的那兩步（Annotate findings、Make SARIF paths repo-relative）。
/// 補錯了 GitHub 就對不上檔案：註記標不到 PR 的行上、code scanning 的位置是不存在的檔案 —— 而且兩者都不報錯。
/// 這裡用 runner 的方式（bash -eo pipefail）真的跑那兩步。形狀照 XamlContrast 的 ActionContractTests。
/// </summary>
public class ActionPathTests
{
    private static readonly string ActionYml = File.ReadAllText(Path.Combine(DataFileTests.RepoRoot()!, "action.yml")).Replace("\r\n", "\n");

    private const string Annotate = "Annotate findings", Sarif = "Make SARIF paths repo-relative";

    /// <summary>（GITHUB_WORKSPACE、working-directory、root、註記該有的路徑、SARIF 該有的 uri）。finding 的檔案是 Views/Main.xaml。</summary>
    public static TheoryData<string, string, string, string, string> RootSpellings()
    {
        const string linux = "/home/runner/work/App/App", windows = @"D:\a\App\App";
        var data = new TheoryData<string, string, string, string, string>();
        void Add(string workspace, string workingDirectory, string root, string file, string? uri = null) =>
            data.Add(workspace, workingDirectory, root, file, uri ?? file);

        Add(linux, ".", ".", "Views/Main.xaml");                          // 前綴要是空的，不能接出 "./Views" 或 "/Views"
        Add(linux, ".", "src", "src/Views/Main.xaml");
        Add(linux, ".", "src/App/", "src/App/Views/Main.xaml");
        Add(linux, "./app/", "./src//x/.", "app/src/x/Views/Main.xaml");
        // 0.13.0 以前都對不上：..、反斜線、workspace 底下的絕對路徑（root 或 working-directory）
        Add(linux, "build", "../src", "src/Views/Main.xaml");
        Add(linux, "build/ci", "../../src/../app", "app/Views/Main.xaml");
        Add(linux, "app", "..", "Views/Main.xaml");
        Add(linux, ".", "src/..hidden/...", "src/..hidden/.../Views/Main.xaml"); // 以點開頭的資料夾名不是 ..
        Add(linux, ".", linux + "/src", "src/Views/Main.xaml");
        Add(linux, ".", linux, "Views/Main.xaml");
        Add(linux, ".", linux + "/", "Views/Main.xaml");
        Add(linux, "app", linux + "/src", "src/Views/Main.xaml");         // root 絕對時 working-directory 不算
        Add(linux, linux + "/build", "../src", "src/Views/Main.xaml");
        Add(linux, ".", linux + "-other/src", "home/runner/work/App/App-other/src/Views/Main.xaml"); // 只是字首相同，不在 workspace 裡
        Add(windows, ".", @"src\App", "src/App/Views/Main.xaml");
        Add(windows, @".\build", @"..\src\App\", "src/App/Views/Main.xaml");
        Add(windows, ".", windows + @"\src", "src/Views/Main.xaml");
        Add(windows, ".", windows + "/src", "src/Views/Main.xaml");       // ${{ github.workspace }}/src
        Add(windows, ".", "D:/a/App/App/src", "src/Views/Main.xaml");
        Add(windows, windows, "src", "src/Views/Main.xaml");
        // SARIF 的 uri 是 URI：空白、%、#、中文要編碼，斜線不編；註記的 file 不是 URI，跳脫照 workflow command 的規格
        Add(linux, ".", "My App", "My App/Views/Main.xaml", "My%20App/Views/Main.xaml");
        Add(linux, "src", "../My App", "My App/Views/Main.xaml", "My%20App/Views/Main.xaml");
        Add(linux, ".", linux + "/My App", "My App/Views/Main.xaml", "My%20App/Views/Main.xaml");
        Add(linux, ".", "50% #1/中文", "50%25 #1/中文/Views/Main.xaml", "50%25%20%231/%E4%B8%AD%E6%96%87/Views/Main.xaml");
        return data;
    }

    [Theory]   // jq 換成把 --arg 記下來的 stub：任何機器都跑得到
    [MemberData(nameof(RootSpellings))]
    public void Both_steps_compute_the_repository_prefix(string workspace, string workingDirectory, string root, string file, string uri)
    {
        _ = uri;   // 編碼在 jq 程式裡，由 The_steps_write_the_repository_path 看
        foreach (var (step, report) in new[] { (Annotate, "xamlfit-report.json"), (Sarif, "xamlfit.sarif") })
        {
            var r = Run(step, workspace, workingDirectory, root, report, "{}", stubJq: true);
            Assert.True(r.Exit == 0, r.Output);
            Assert.Equal($"root={file.Replace("%25", "%")[..^"Views/Main.xaml".Length]}\n", r.JqArgs);
        }
        Assert.Contains("""|= (($root + .) | split("/") | map(@uri) | join("/"))""", ActionYml);
    }

    [JqTheory]   // 同一件事用真的 jq 跑到底：印出來的註記與改寫後的 SARIF
    [MemberData(nameof(RootSpellings))]
    public void The_steps_write_the_repository_path(string workspace, string workingDirectory, string root, string file, string uri)
    {
        var a = Run(Annotate, workspace, workingDirectory, root, "xamlfit-report.json", """
            { "findings": [ { "site": "Views/Main.xaml:42", "severity": "fail", "kind": "overflow", "culture": "de", "key": "Save", "actualPx": 83.6, "limitPx": 70 } ] }
            """);
        Assert.True(a.Exit == 0, a.Output);
        Assert.StartsWith($"::error file={file},line=42::", a.Output, StringComparison.Ordinal);

        var s = Run(Sarif, workspace, workingDirectory, root, "xamlfit.sarif", CliSarif("Views/Main.xaml"));
        Assert.True(s.Exit == 0, s.Output);
        Assert.Equal([uri], UrisOf(s.Report));
    }

    /// <summary>
    /// 2026-12-25 稽核 F17：`@` 開頭的 version 會被 dotnet 的命令列剖析器當成回應檔（換成檔案裡的每一行），
    /// 繞過「不准以 - 開頭」那一道，加進 --add-source、--configfile。Validate inputs 要在裝之前擋下來，而且講得出是哪一個 input。
    /// </summary>
    [Theory]
    [InlineData("@../../App/App/x.rsp", "version must not start with '@'")]
    [InlineData("@x", "version must not start with '@'")]
    [InlineData("-x", "version must not start with '-'")]
    [InlineData("0.15.0 --add-source x", "version must be a NuGet version")]
    [InlineData("0.15.0;x", "version must be a NuGet version")]
    [InlineData("0.15.0${IFS}x", "version must be a NuGet version")]
    [InlineData("0.15.0", null)]
    [InlineData("0.15.0-beta.1", null)]
    [InlineData("0.*", null)]
    [InlineData("[0.15,0.16)", null)]
    [InlineData("", null)]
    public void Validate_refuses_a_version_dotnet_would_read_as_something_else(string version, string? refusal)
    {
        // workspace 要真的存在：working-directory 不存在會被拒收（fail closed）
        var r = Run("Validate inputs", Path.GetTempPath().Replace('\\', '/'), ".", ".", "unused.txt", "", env: new Dictionary<string, string>
        {
            ["XF_VERSION"] = version,
            ["XF_ARTIFACT_NAME"] = "xamlfit-report",
            ["XF_PSEUDO"] = "false",
            ["XF_COMMENT"] = "true",
            ["XF_UPLOAD_REPORT"] = "true",
            ["XF_SARIF"] = "false",
        }, readBack: "xamlfit-refused.txt");
        if (refusal is null)
        {
            Assert.True(r.Exit == 0, r.Output);
            Assert.Equal("", r.Report);
        }
        else
        {
            Assert.True(r.Exit == 2, r.Output);
            Assert.Contains(refusal, r.Report, StringComparison.Ordinal);
        }
    }

    [Fact]   // Action 把整條 uri 一起編碼，前提是 CLI 輸出的是原樣的路徑。CLI 哪天自己編碼，Action 就要改成只編前綴
             // （不然 %20 會變成 %2520）—— 這條紅了就是在提醒你
    public void The_cli_writes_sarif_paths_unencoded() => Assert.Equal(["My Views/50% #1.xaml"], UrisOf(CliSarif("My Views/50% #1.xaml")));

    private static string CliSarif(string file) => CheckDiagnostics.ToSarif(
        [new FitFinding { Kind = FitKind.Overflow, Severity = FitSeverity.Fail, Key = "Save", Culture = "de", Text = "Speichern", Site = file + ":42", LimitPx = 70, ActualPx = 83.6 }],
        "0.0.0-test");

    private static List<string?> UrisOf(string sarif) =>
        [.. JsonDocument.Parse(sarif).RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray()
            .Select(x => x.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("artifactLocation").GetProperty("uri").GetString())];

    /// <summary>bash 跑得到 jq 才跑。GitHub 的 runner 都有，所以在那裡不略過：沒有就該紅，不能看起來像跑過。</summary>
    public sealed class JqTheoryAttribute : TheoryAttribute
    {
        public JqTheoryAttribute()
        {
            var exe = OperatingSystem.IsWindows() ? "jq.exe" : "jq";
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" &&
                !(Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Any(d => File.Exists(Path.Combine(d, exe))))
                Skip = "jq is not installed here; GitHub's runners have it, so CI runs this";
        }
    }

    /// <summary>step 的 `run: |` 內容（去掉 8 格縮排）。</summary>
    private static string Script(string step)
    {
        var m = Regex.Match(ActionYml, $@"^    - name: {Regex.Escape(step)}\n(?:(?!    - name: ).*\n)*?      run: \|\n(?<body>(?:(?:        .*)?\n)*)", RegexOptions.Multiline);
        Assert.True(m.Success, $"action.yml: step `{step}` not found");
        return string.Join("\n", m.Groups["body"].Value.Split('\n').Select(l => l.Length >= 8 ? l[8..] : l.TrimStart()));
    }

    /// <summary>bash：Linux/macOS 用 PATH 上的；Windows 用 Git Bash（從 PATH 上的 git.exe 反推，避開 System32 的 WSL 啟動器）。</summary>
    private static string BashPath()
    {
        if (!OperatingSystem.IsWindows()) return "bash";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            if (File.Exists(Path.Combine(dir, "git.exe")))
                foreach (var relative in new[] { @"..\bin", "", @"..\..\bin" })   // Git\cmd、Git\bin、Git\mingw64\bin
                    if (Path.GetFullPath(Path.Combine(dir, relative, "bash.exe")) is var bash && File.Exists(bash)) return bash;
        var fallback = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files", "Git", "bin", "bash.exe");
        return File.Exists(fallback) ? fallback : throw new InvalidOperationException("Git Bash not found; this test needs it");
    }

    /// <summary>Output：stdout 接 stderr；JqArgs：stub 記到的 --arg；Report：跑完之後那個報告檔的內容。</summary>
    private sealed record StepRun(int Exit, string Output, string JqArgs, string Report);

    /// <summary>
    /// 2026-12-25 PR #76 的自動安全審查：working-directory（或它上面某一層）是 PR 放的連結時，
    /// cd 進去之後 CLI 已經在連結的另一邊、自己的檢查查不到 —— Validate inputs 要在裝之前擋。
    /// Windows 上建不了符號連結時用 junction（Git Bash 的 [ -L ] 也認得）。
    /// </summary>
    [Theory]
    [InlineData("{ws}/lnk", true)]
    [InlineData("{ws}/lnk/", true)]
    [InlineData("{ws}/lnk/sub", true)]
    [InlineData("{ws}/real", false)]
    [InlineData("{ws}/real/", false)]
    [InlineData("{ws}", false)]
    [InlineData("{out}/../ws/lnk", true)]     // workspace 外面的絕對路徑只看自己：它自己就是那個連結
    [InlineData("{out}/../ws/lnk/", true)]    // 結尾有 / 時 [ -L ] 不成立，要先去掉
    [InlineData("{out}/../ws/lnk/sub", true)] // 第二輪審查：字面上不在 workspace 底下，收好之後在
    [InlineData("{ws}//lnk", true)]
    [InlineData("{ws}/./lnk/sub", true)]
    [InlineData("{ws}/lnk/..", true)]         // runner 的 chdir 照實體走：lnk/.. 是 out 的上一層，不是 ws
    [InlineData("{ws}/real/../real", false)]
    [InlineData("lnk/sub", true)]             // 相對路徑由 workspace 算
    [InlineData("real", false)]
    [InlineData("{WS}/lnk/sub", true)]        // 大小寫不同（只在不分大小寫的 Windows 上跑）
    [InlineData("{ws}/nope", true)]           // 不存在：不知道它會變成什麼，拒收
    [InlineData("{ws}/dang", true)]           // 懸空的連結：要報「連結」，不是「不存在」（存在要走完之後才問，-d 會跟著連結走）
    [InlineData("{ws}/real/../../ws/lnk", true)] // 出去再進來
    [InlineData("{ws}/../ws/real", false)]
    [InlineData("{ws}/real/../../outlnk/sub", false)] // 出了 workspace 之後的連結是機器層級的，放行
    public void Validate_refuses_a_working_directory_that_goes_through_a_link(string spelling, bool refused)
    {
        var temp = Directory.CreateTempSubdirectory("xf-wd").FullName;
        try
        {
            var ws = Directory.CreateDirectory(Path.Combine(temp, "ws")).FullName;
            var outside = Directory.CreateDirectory(Path.Combine(temp, "out")).FullName;
            Directory.CreateDirectory(Path.Combine(outside, "sub"));
            Directory.CreateDirectory(Path.Combine(ws, "real"));
            if (!TryDirLink(Path.Combine(ws, "lnk"), outside)) return;
            if (!TryDirLink(Path.Combine(temp, "outlnk"), outside)) return;
            var gone = Directory.CreateDirectory(Path.Combine(temp, "gone")).FullName;
            if (!TryDirLink(Path.Combine(ws, "dang"), gone)) return;
            Directory.Delete(gone);

            string Unix(string p) => p.Replace('\\', '/');
            if (spelling.Contains("{WS}") && !OperatingSystem.IsWindows()) return;
            var wd = spelling.Replace("{ws}", Unix(ws)).Replace("{WS}", Unix(ws).ToUpperInvariant()).Replace("{out}", Unix(outside));
            var r = Run("Validate inputs", Unix(ws), wd, ".", "unused.txt", "", env: new Dictionary<string, string>
            {
                ["XF_ARTIFACT_NAME"] = "xamlfit-report",
                ["XF_PSEUDO"] = "false",
                ["XF_COMMENT"] = "true",
                ["XF_UPLOAD_REPORT"] = "true",
                ["XF_SARIF"] = "false",
            }, readBack: "xamlfit-refused.txt");
            if (refused)
            {
                Assert.True(r.Exit == 2, r.Output);
                Assert.Contains("working-directory", r.Report, StringComparison.Ordinal);
                Assert.Contains(spelling.EndsWith("nope", StringComparison.Ordinal) ? "does not exist" : "symbolic link or junction", r.Report, StringComparison.Ordinal);
            }
            else
            {
                Assert.True(r.Exit == 0, r.Output);
                Assert.Equal("", r.Report);
            }
        }
        finally
        {
            try
            {
                foreach (var link in new[] { Path.Combine(temp, "ws", "lnk"), Path.Combine(temp, "outlnk"), Path.Combine(temp, "ws", "dang") })
                    if (new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link);   // 先拿掉連結本身：遞迴刪除碰到 junction 會被拒
                Directory.Delete(temp, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>資料夾連結：先試符號連結，Windows 上建不了時改用 junction（不需要權限）。都不行就印出來、不算通過。</summary>
    private static bool TryDirLink(string link, string target)
    {
        try { Directory.CreateSymbolicLink(link, target); return true; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            if (OperatingSystem.IsWindows())
            {
                using var p = Process.Start(new ProcessStartInfo("cmd.exe")
                {
                    ArgumentList = { "/c", "mklink", "/J", link, target },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                })!;
                p.WaitForExit();
                if (p.ExitCode == 0 && Directory.Exists(link)) return true;
            }
            Console.Error.WriteLine("ActionPathTests: 這台機器建不了資料夾連結，working-directory 的連結檢查沒有被真的驗證到。");
            return false;
        }
    }

    /// <summary>step 的整段（從 `- name:` 到下一步之前），看 step 層級的鍵用。</summary>
    private static string Step(string step)
    {
        var m = Regex.Match(ActionYml, $@"^    - name: {Regex.Escape(step)}\n(?:(?!    - name: ).*\n)*", RegexOptions.Multiline);
        Assert.True(m.Success, $"action.yml: step `{step}` not found");
        return m.Value;
    }

    /// <summary>
    /// Run check 刻意不寫 `working-directory:`（XamlContrast 2.6.1 同一條）：寫了的話 runner 在跑腳本**之前**就切進去，
    /// 查連結（Validate inputs）跟「進去」分在兩步，順序一被搬動就變成先進、後查 —— 連結指到網路分享時，Windows runner
    /// 在檢查之前就已經連出去、交出憑證了。這裡釘住：沒有一步讓 runner 替我們進 working-directory；查連結的那一步排在前面、
    /// 自己從 workspace 跑；Run check 自己 cd，排在 `::stop-commands::` 與 CLI 之前。
    /// </summary>
    [Fact]
    public void The_check_step_enters_the_working_directory_itself_after_validate_checked_it()
    {
        Assert.DoesNotMatch(@"(?m)^\s+working-directory:\s*\$\{\{\s*inputs\.working-directory", ActionYml);
        Assert.DoesNotMatch(@"(?m)^      working-directory:", Step("Validate inputs"));
        Assert.DoesNotMatch(@"(?m)^      working-directory:", Step(Check));
        Assert.Contains("if [ -L \"$p\" ]; then refuse", Script("Validate inputs"), StringComparison.Ordinal);
        Assert.True(ActionYml.IndexOf("    - name: Validate inputs\n", StringComparison.Ordinal) < ActionYml.IndexOf($"    - name: {Check}\n", StringComparison.Ordinal));
        var script = Script(Check);
        var cd = script.IndexOf("cd -P -- \"$wd\"", StringComparison.Ordinal);
        Assert.True(cd >= 0, "Run check does not cd into the working directory itself");
        Assert.True(cd < script.IndexOf("echo \"::stop-commands::", StringComparison.Ordinal), "the cd must come before ::stop-commands::, or its annotation is not read");
        Assert.True(cd < script.IndexOf("\"$RUNNER_TEMP/xamlfit-tool/xamlfit\"", StringComparison.Ordinal), "the cd must come before the CLI runs");
    }

    /// <summary>
    /// Run check 自己進的資料夾，要是 Validate inputs 查過的那一個：相對路徑從 workspace 算（不是從這一步剛好在的地方）、
    /// 反斜線當分隔、`..` 照實體走（runner 的 chdir 與 Validate inputs 的 -L 都是照實體的）。
    /// 進不去的：exit=2、沒有報告、CLI 沒跑，註記不印那個值 —— 之後幾步照「CLI exit 2、沒有報告」的路走，Enforce gate 擋。
    /// workspace 外面那個連結建不了的機器上，那一案略過（印出來）。
    /// </summary>
    [Theory]
    [InlineData(".", "ws")]
    [InlineData("", "ws")]
    [InlineData("sub", "ws/sub")]
    [InlineData("./sub//deeper/.", "ws/sub/deeper")]
    [InlineData(@"sub\deeper", "ws/sub/deeper")]
    [InlineData("sub/../sub/deeper", "ws/sub/deeper")]
    [InlineData("{ws}/sub", "ws/sub")]
    // workspace 外面的連結後面的 ..：交給作業系統解，跟 Validate inputs 查的時候一樣。Linux／macOS 照實體（far/ws/sub）；
    // bash 預設的 cd 照字面消掉 .. 會回到 ws/sub —— 那不是查過的那條路。Windows 的路徑本來就照字面解（{far} 換成 ws）
    [InlineData("{lnk}/../ws/sub", "{far}/ws/sub")]
    [InlineData("nope", null)]
    [InlineData("sub/nope", null)]
    public void The_check_runs_in_the_working_directory(string spelling, string? expected)
    {
        var temp = Directory.CreateTempSubdirectory("xf-cd").FullName;
        try
        {
            var ws = Path.Combine(temp, "ws");
            Directory.CreateDirectory(Path.Combine(ws, "sub", "deeper"));
            Directory.CreateDirectory(Path.Combine(temp, "far", "ws", "sub"));
            var deep = Directory.CreateDirectory(Path.Combine(temp, "far", "deep")).FullName;
            if (spelling.Contains("{lnk}", StringComparison.Ordinal) && !TryDirLink(Path.Combine(temp, "lnk"), deep)) return;

            string Unix(string p) => p.Replace('\\', '/');
            var wd = spelling.Replace("{ws}", Unix(ws)).Replace("{lnk}", Unix(Path.Combine(temp, "lnk")));
            // CLI 換成只在目前資料夾留個記號的 stub
            var r = Run(Check, Unix(ws), wd, ".", "unused.txt", "", readBack: "github-output", setup: runnerTemp =>
            {
                var tool = Path.Combine(runnerTemp, "xamlfit-tool", "xamlfit");
                Directory.CreateDirectory(Path.GetDirectoryName(tool)!);
                File.WriteAllText(tool, "#!/usr/bin/env bash\n: > cli-was-here\n");
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            });

            Assert.True(r.Exit == 0, r.Output);
            expected = expected?.Replace("{far}/ws", OperatingSystem.IsWindows() ? "ws" : "far/ws");
            var marked = new[] { "ws", "ws/sub", "ws/sub/deeper", "far/ws/sub", "far/deep" }
                .Where(d => File.Exists(Path.Combine(temp, d, "cli-was-here"))).ToList();
            if (expected is null)
            {
                Assert.Equal("exit=2\n", r.Report);
                Assert.Empty(marked);
                Assert.Contains("::error title=XamlFit action::working-directory does not exist or cannot be entered", r.Output, StringComparison.Ordinal);
                Assert.DoesNotContain("::stop-commands::", r.Output, StringComparison.Ordinal);
                Assert.DoesNotContain("nope", r.Output, StringComparison.Ordinal);
            }
            else
            {
                Assert.Equal("exit=0\n", r.Report);
                Assert.Equal([expected], marked);
            }
        }
        finally
        {
            try
            {
                var link = Path.Combine(temp, "lnk");
                if (new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link);   // 先拿掉連結本身：遞迴刪除碰到 junction 會被拒
                Directory.Delete(temp, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private const string Check = "Run check";

    private static StepRun Run(string step, string workspace, string workingDirectory, string root, string reportName, string report, bool stubJq = false,
        IReadOnlyDictionary<string, string>? env = null, string? readBack = null, Action<string>? setup = null)
    {
        var temp = Directory.CreateTempSubdirectory("xf-action").FullName;
        try
        {
            setup?.Invoke(temp);
            string Unix(string p) => p.Replace('\\', '/');
            string Text(string name) => Path.Combine(temp, name) is var f && File.Exists(f) ? File.ReadAllText(f).Replace("\r\n", "\n") : "";
            var stub = stubJq
                ? """
                  jq() {
                    while [ "$#" -gt 0 ]; do
                      if [ "$1" = --arg ]; then printf '%s=%s\n' "$2" "$3" >> "$RUNNER_TEMP/jq-args"; fi
                      shift
                    done
                  }

                  """.Replace("\r\n", "\n")
                : "";
            var script = Path.Combine(temp, "step.sh");
            File.WriteAllText(script, stub + Script(step));
            File.WriteAllText(Path.Combine(temp, reportName), report);

            var psi = new ProcessStartInfo(BashPath())
            {
                WorkingDirectory = temp,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,   // 中文 Windows 的預設是 Big5
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
            };
            foreach (var a in new[] { "--noprofile", "--norc", "-eo", "pipefail", Unix(script) }) psi.ArgumentList.Add(a);
            psi.Environment["RUNNER_TEMP"] = Unix(temp);
            psi.Environment["GITHUB_OUTPUT"] = Unix(Path.Combine(temp, "github-output"));
            psi.Environment["GITHUB_WORKSPACE"] = workspace;
            psi.Environment["XF_ROOT"] = root;
            psi.Environment["XF_WORKDIR"] = workingDirectory;
            foreach (var (name, value) in env ?? new Dictionary<string, string>()) psi.Environment[name] = value;
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            Assert.True(p.WaitForExit(30_000), "bash did not finish within 30 seconds");
            return new StepRun(p.ExitCode, stdout.Result.Replace("\r\n", "\n") + stderr.Result, Text("jq-args"), Text(readBack ?? reportName));
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch (IOException) { }
        }
    }
}
