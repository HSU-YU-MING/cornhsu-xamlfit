using System.Text.RegularExpressions;

namespace XamlFit.Tests;

/// <summary>repo 裡不是程式碼、但會影響工具行為的檔案。</summary>
public class DataFileTests
{
    /// <summary>repo 的根目錄；不是從 repo 裡跑（例如只拿到測試組件）時是 null。</summary>
    internal static string? RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "XamlFit.slnx"))) dir = dir.Parent;
        return dir?.FullName;
    }

    /// <summary>
    /// 從 repo 裡建置、跑測試的時候，<see cref="RepoRoot"/> 一定要找得到。
    ///
    /// ⚠ 十個讀 repo 檔案的測試（action.yml 的契約、漏翻檢查、嵌入表與 data/ 一致⋯）在
    ///   RepoRoot() 回 null 時直接 return —— 那是給「只拿到測試組件」的情況留的路。
    ///   但它也代表：XamlFit.slnx 一旦改名或搬家，這十個測試會**全部安靜地通過**，CI 一個紅燈都沒有。
    ///   這一案在「測試組件明明就在 repo 的 tests/XamlFit.Tests/bin 底下」時要求找得到根目錄，
    ///   把那條退路限縮回它本來的用途。
    /// </summary>
    [Fact]
    public void The_repo_root_is_found_when_the_tests_run_from_the_repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !(dir.Name == "XamlFit.Tests" && dir.Parent?.Name == "tests")) dir = dir.Parent;
        var checkout = dir?.Parent?.Parent;
        if (checkout is null || !Directory.Exists(Path.Combine(checkout.FullName, "src", "XamlFit.Core"))) return;   // 真的不在 repo 裡

        Assert.True(RepoRoot() == checkout.FullName,
            $"the tests run from {checkout.FullName} but RepoRoot() found {RepoRoot() ?? "nothing"}: " +
            "every test that reads a repo file would silently pass — update RepoRoot() to the new solution name");
    }

    /// <summary>
    /// data/ 底下的表與 XamlFit.Core 裡嵌入的副本必須一樣。
    /// 工具讀的是嵌入的那份；只改 data/ 的話，文件說的跟工具做的就不一樣了。
    /// </summary>
    [Theory]
    [InlineData("control-chrome.json")]
    [InlineData("font-fallback.json")]
    [InlineData("theme-chrome.json")]
    [InlineData("avalonia-fluent-chrome.json")]
    public void The_embedded_copy_matches_data(string name)
    {
        if (RepoRoot() is not { } root) return;
        var data = File.ReadAllText(Path.Combine(root, "data", name)).ReplaceLineEndings();
        var embedded = File.ReadAllText(Path.Combine(root, "src", "XamlFit.Core", name)).ReplaceLineEndings();
        Assert.True(data == embedded, $"data/{name} and src/XamlFit.Core/{name} differ: copy data/ over the embedded file");
    }

    /// <summary>
    /// ⚠ action.yml 的輸入一律經過 env: 傳給腳本。直接把 ${{ inputs.x }} 插進 run: 的腳本裡，
    ///   一個接到 PR 作者控制的值的輸入就能在 runner 上執行任意指令。
    /// </summary>
    [Fact]
    public void The_action_never_interpolates_an_input_into_a_shell_script() => NoExpressionInRun("action.yml");

    /// <summary>
    /// 發版流程的版本號來自 tag 名稱 —— 推 tag 的人決定的字串。2026-12-24 稽核之前直接
    /// <c>${{ steps.version.outputs.version }}</c> 展開在 <c>run:</c> 裡：tag 的 glob 只管開頭，
    /// <c>v1.2.3$(…)</c> 這種名字照樣觸發，而那一段會被 shell 執行，旁邊就是 OIDC 換來的發版金鑰。
    /// </summary>
    [Fact]
    public void The_release_workflow_never_interpolates_into_a_shell_script() => NoExpressionInRun(".github/workflows/release.yml");

    private static void NoExpressionInRun(string relative)
    {
        if (RepoRoot() is not { } root) return;
        // 只看 run: 腳本的內容：if:、with:、working-directory: 是 runner 的表達式與參數，不經過 shell（XamlContrast 的 Action 也這樣用）。
        // run: | 的區塊從那一行起，到縮排回到 run: 的層級為止；工作流程檔的步驟是 `- run:`
        var file = Path.GetFileName(relative);
        var lines = File.ReadAllLines(Path.Combine(root, relative));
        var offenders = new List<string>();
        var runIndent = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var indent = line.Length - line.TrimStart().Length;
            if (runIndent >= 0 && line.Trim().Length > 0 && indent <= runIndent) runIndent = -1;
            if (runIndent < 0)
            {
                var m = Regex.Match(line, @"^(\s+)(?:-\s+)?run:\s*(\|?)\s*(.*)$");
                if (!m.Success) continue;
                if (m.Groups[2].Value == "|") { runIndent = m.Groups[1].Length; continue; }
                if (m.Groups[3].Value.Contains("${{", StringComparison.Ordinal)) offenders.Add($"{file}:{i + 1}: {line.Trim()}");
                continue;
            }
            if (line.Contains("${{", StringComparison.Ordinal) && !line.TrimStart().StartsWith('#'))
                offenders.Add($"{file}:{i + 1}: {line.Trim()}");
        }
        Assert.True(offenders.Count == 0, string.Join(Environment.NewLine, offenders));
    }
    /// <summary>
    /// 包進 XamlFit.Core 的每一份量測表都要在 THIRD-PARTY-NOTICES.md 有一段（2026-12-24 稽核：六份沒寫）。
    /// 綱要是自己的，不算。
    /// </summary>
    [Fact]
    public void Every_embedded_data_file_has_a_third_party_notice()
    {
        if (RepoRoot() is not { } root) return;
        var csproj = File.ReadAllText(Path.Combine(root, "src", "XamlFit.Core", "XamlFit.Core.csproj"));
        var notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.md"));
        var embedded = Regex.Matches(csproj, "<EmbeddedResource Include=\"([^\"]+)\"")
            .Select(m => Path.GetFileName(m.Groups[1].Value))
            .Where(f => !f.EndsWith(".schema.json", StringComparison.Ordinal))
            .ToList();
        Assert.True(embedded.Count >= 10, $"read only {embedded.Count} embedded files from the csproj");
        var missing = embedded.Where(f => !notices.Contains("`" + f + "`", StringComparison.Ordinal)
                                          && !notices.Contains("/" + f + "`", StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, "THIRD-PARTY-NOTICES.md has no section for: " + string.Join(", ", missing));
    }
}
