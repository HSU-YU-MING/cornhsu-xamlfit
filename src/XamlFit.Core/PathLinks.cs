namespace XamlFit.Core;

/// <summary>
/// 讀（或寫）一個操作者給的路徑之前，問它是不是經過符號連結。
///
/// ⚠ 為什麼要問：CI 上的工作資料夾是 pull request 的 checkout，而 git 會把 commit 進去的符號連結照樣建出來。
///   操作者寫 <c>root: src/App</c>、<c>--sarif fit.sarif</c>，PR 可以把 <c>src/App</c> 換成指向 runner 上別的專案的連結、
///   把 <c>fit.sarif</c> 換成指向 runner 自己的執行檔的連結 —— 字面上的路徑沒變，讀寫的卻是 repo 外面的東西
///   （指向 UNC 的連結還會讓 Windows 先拿 runner 的身分去跟那台機器驗證）。2026-12-25 稽核 F14、F16、F21、F33。
///   掃描時的子資料夾與檔案早就不跟連結（<c>XamlScanner.EnumerateFiltered</c>、<c>Probe</c>），漏的是起點本身。
///
/// ⚠ 只看 <see cref="FileSystemInfo.LinkTarget"/>（符號連結與 Windows 的 junction 都有），不看 ReparsePoint 屬性：
///   OneDrive 的雲端檔與資料夾也帶 ReparsePoint，那是真的檔案（<c>XamlScanner.EnumerateFiltered</c> 對檔案是同一個取捨）。
/// ⚠ 只檢查**目前的資料夾以下**的那幾層：路徑在目前的資料夾外面時只看它自己。
///   目前的資料夾以上的連結是機器的、不是 repo 的（macOS 的 <c>/tmp</c> → <c>/private/tmp</c>、<c>/var</c>），
///   拿它們擋人等於擋掉一整台機器上的合法用法。CI 上目前的資料夾就是 checkout 或它底下的資料夾。
/// ⚠ 每一層都先問 LinkTarget（不跟著連結走）；不能先呼叫 File.Exists／Directory.Exists —— 那兩個會跟著連結走，
///   指向 UNC 的連結在那一刻就已經連出去了。
/// </summary>
public static class PathLinks
{
    /// <summary>
    /// <paramref name="path"/> 經過的第一個符號連結（完整路徑）；沒有就 null。
    /// 檢查範圍見類別說明：在 <paramref name="anchor"/>（預設是目前的資料夾）底下時是 anchor 以下的每一層（含它自己），
    /// 不在底下時只看它自己。不存在的路徑不是連結（回 null，讓呼叫端照原本的方式說「找不到」）。
    /// </summary>
    public static string? FirstLink(string path, string? anchor = null) =>
        anchor is not null ? FirstLinkUnder(path, anchor) : FirstLinkFrom(path, Directory.GetCurrentDirectory());

    /// <summary>
    /// 沒指定 anchor 時的版本：目前的資料夾、與這個路徑所在的 checkout（往上**最外層**有 <c>.git</c> 的資料夾）
    /// 兩個裡包含這個路徑的最外層那一個當 anchor。
    /// </summary>
    /// <remarks>
    /// ⚠ 2026-12-25 PR #76 的自動安全審查：只拿目前的資料夾當 anchor 的話，路徑在它外面就只看最後一段 ——
    ///   Action 的 <c>working-directory: sub</c> 配 <c>--sarif ../reports/r.json</c>，PR 把 <c>reports/</c> 換成連結就寫穿過去。
    ///   checkout 也是 repo 放的，所以它底下每一層都查。取最外層、不取最近的：最近的那個可能是 PR 自己放的 <c>.git</c> 檔。
    ///   找不到 <c>.git</c> 就照舊（不知道那些資料夾是誰放的，例如 macOS 的 <c>/tmp</c>）。
    /// </remarks>
    internal static string? FirstLinkFrom(string path, string workingDirectory)
    {
        string full, cwd;
        try
        {
            full = Trim(Path.GetFullPath(path));
            cwd = Trim(Path.GetFullPath(workingDirectory));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException
                                       or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
        string? anchor = null;
        foreach (var c in new[] { cwd, CheckoutAbove(full, cwd) })
            if (c is not null && IsUnder(c, full) && (anchor is null || c.Length < anchor.Length))
                anchor = c;
        return anchor is not null ? FirstLinkUnder(full, anchor) : IsLink(full) ? full : null;
    }

    /// <summary>
    /// 這個路徑上面最外層有 <c>.git</c>（資料夾或檔）的那一層；沒有就 null。
    /// **由上往下**找，第一個找到的就是最外層。本身是連結的那一層不能當 checkout（PR 可以放一個指向別的 repo 的連結）。
    /// </summary>
    /// <remarks>
    /// ⚠ 只有**目前的資料夾上面**的連結照樣往下找（第三輪審查：其他連結可能是 PR 放的，不能穿過去探）。
    /// ⚠ 碰到連結**不停**、照樣往下找（2026-12-25 PR #76 第二輪自動審查）：第一版碰到連結就回 null，於是 checkout 上面
    ///   只要有一個機器層級的連結（自架 runner 把工作資料夾放在連結底下），整個 checkout 錨點就消失、退回只看最後一段 ——
    ///   PR 放在 checkout 裡的 <c>reports</c> 連結又查不到了。找到 <c>.git</c> 之前經過的連結都在 checkout 外面，不是 PR 放的。
    ///   代價：沒有 checkout 的資料夾（解開的壓縮檔）裡，一個指向「另一個有 <c>.git</c> 的資料夾」的連結底下那一層會被當成 checkout。
    ///   那要 PR 事先知道機器上哪裡有別的 repo，而且掃的根本不是 checkout，這裡不擋。
    /// </remarks>
    internal static string? CheckoutAbove(string full, string? workingDirectory = null)
    {
        var sep = Path.DirectorySeparatorChar;
        var root = Path.GetPathRoot(full) ?? "";
        for (var i = root.Length; i < full.Length; i++)
        {
            if (full[i] != sep && full[i] != Path.AltDirectorySeparatorChar) continue;
            var level = full[..i];
            if (level.Length > root.Length && IsLink(level))
            {
                // 目前的資料夾上面的連結是機器層級的（作業系統本來就穿過它才到得了目前的資料夾），往下照樣找；
                // 其他的連結可能是 PR 放的：不往下探（指向 UNC 的話一探就連出去），沒有 checkout 錨點
                if (workingDirectory is not null && IsUnder(level, workingDirectory)) continue;
                return null;
            }
            if (HasGit(level.Length == 0 ? root : level)) return Trim(level.Length == 0 ? root : level);
        }
        return full.Length > root.Length && !IsLink(full) && HasGit(full) ? full : null;   // 路徑本身就是 checkout

        static bool HasGit(string dir)
        {
            var git = Path.Combine(dir, ".git");
            try
            {
                var info = new FileInfo(git);
                return info.LinkTarget is not null || (int)info.Attributes != -1;   // 存在（資料夾或檔）；不跟連結
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                           or NotSupportedException or System.Security.SecurityException)
            {
                return false;
            }
        }
    }

    private static bool IsUnder(string top, string full)
    {
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var sep = Path.DirectorySeparatorChar;
        return string.Equals(full, top, cmp) || full.StartsWith(top.EndsWith(sep) ? top : top + sep, cmp);
    }

    private static string? FirstLinkUnder(string path, string anchor)
    {
        string full, top;
        try
        {
            full = Trim(Path.GetFullPath(path));
            top = Trim(Path.GetFullPath(anchor));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException
                                       or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;   // 路徑本身就不合法：讓呼叫端照原本的方式失敗
        }

        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var sep = Path.DirectorySeparatorChar;
        var topWithSep = top.EndsWith(sep) ? top : top + sep;
        if (!full.StartsWith(topWithSep, cmp)) return IsLink(full) ? full : null;

        // anchor 底下的每一層，由上往下：中間那一層是連結的話，下面的每一層都已經在連結的另一邊
        for (var i = topWithSep.Length; i <= full.Length; i++)
        {
            if (i < full.Length && full[i] != sep && full[i] != Path.AltDirectorySeparatorChar) continue;
            var current = full[..i];
            if (IsLink(current)) return current;
        }
        return null;
    }

    /// <summary>這個路徑本身是不是符號連結或 junction（不跟著它走；讀不到屬性當成是 —— 不要去碰它）。</summary>
    public static bool IsLink(string path)
    {
        try { return new FileInfo(path).LinkTarget is not null; }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;   // 不合法的路徑不是連結，呼叫端照原本的方式失敗
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// 存在、是檔案、而且本身不是連結或 reparse point（跟 <c>XamlScanner.Probe</c> 的最後一層同一套判斷）。
    /// 用來取代 File.Exists：那個會跟著連結走。
    /// </summary>
    public static bool IsPlainFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.LinkTarget is not null) return false;
            var attrs = info.Attributes;   // 不存在時是 -1（取值不丟例外）
            return (int)attrs != -1 && !attrs.HasFlag(FileAttributes.ReparsePoint) && !attrs.HasFlag(FileAttributes.Directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                                       or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static string Trim(string full)
    {
        var root = Path.GetPathRoot(full) ?? "";
        return full.Length > root.Length ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
    }
}
