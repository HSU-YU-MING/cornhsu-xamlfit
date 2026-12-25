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
    internal static string? FirstLinkFrom(string path, string workingDirectory, Func<string, bool>? isRemoteTarget = null)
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
        // 在目前的資料夾底下：先由上往下查那一段（碰到第一個連結就停、不穿過去），再去找 checkout（第五輪審查）
        if (IsUnder(cwd, full) && FirstLinkUnder(full, cwd) is { } underCwd) return underCwd;
        var (checkout, unknownLink, remoteLink) = CheckoutAbove(full, cwd, isRemoteTarget);
        // 途中有一個（可能隔了好幾跳）連到網路上的連結：報**那一個**，後面一步都不再碰它（第五輪審查：以前重問的是第一個來路不明的連結）
        if (remoteLink is not null) return remoteLink;
        // checkout 在一個「不知道是誰放的」連結底下（不在目前的資料夾上面）：報那個連結，不要退回只看最後一段（fail closed）
        if (unknownLink is not null && checkout is not null) return unknownLink;
        string? anchor = null;
        foreach (var c in new[] { cwd, checkout })
            if (c is not null && IsUnder(c, full) && (anchor is null || c.Length < anchor.Length))
                anchor = c;
        return anchor is not null ? FirstLinkUnder(full, anchor) : IsLink(full) ? full : null;
    }

    /// <summary>
    /// 這個路徑上面最外層有 <c>.git</c>（資料夾或檔）的那一層（<c>Checkout</c>），以及途中經過的第一個「不知道是誰放的」連結
    /// （<c>UnknownLink</c>：不在目前的資料夾上面的連結），以及途中會連到網路上的那個連結（<c>RemoteLink</c>，找到就停）。都沒有就是 null。
    /// **由上往下**找，第一個找到的就是最外層。本身是連結的那一層不能當 checkout（PR 可以放一個指向別的 repo 的連結）。
    /// </summary>
    /// <remarks>
    /// ⚠ 第四輪審查：「在不在目前的資料夾上面」比的是寫出來的路徑，而 Linux 的目前資料夾是實體路徑 —— 對不上時不能退回只看
    ///   最後一段。所以不知道是誰放的連結照樣往下找（目標是本機的才找；指向 UNC 的不碰、直接回報），找到 checkout 的話
    ///   由 <see cref="FirstLinkFrom"/> 報那個連結（fail closed）；一路都沒有 checkout 才照舊（macOS 的 <c>/tmp</c> 不會被拒）。
    /// ⚠ 第三輪審查：不在目前的資料夾上面的連結可能是 PR 放的，指向 UNC 的話一探就連出去 —— 那種不穿過去。
    /// ⚠ 碰到連結**不停**、照樣往下找（2026-12-25 PR #76 第二輪自動審查）：第一版碰到連結就回 null，於是 checkout 上面
    ///   只要有一個機器層級的連結（自架 runner 把工作資料夾放在連結底下），整個 checkout 錨點就消失、退回只看最後一段 ——
    ///   PR 放在 checkout 裡的 <c>reports</c> 連結又查不到了。找到 <c>.git</c> 之前經過的連結都在 checkout 外面，不是 PR 放的。
    ///   代價：沒有 checkout 的資料夾（解開的壓縮檔）裡，一個指向「另一個有 <c>.git</c> 的資料夾」的連結底下那一層會被當成 checkout。
    ///   那要 PR 事先知道機器上哪裡有別的 repo，而且掃的根本不是 checkout，這裡不擋。
    /// </remarks>
    internal static (string? Checkout, string? UnknownLink, string? RemoteLink) CheckoutAbove(
        string full, string? workingDirectory = null, Func<string, bool>? isRemoteTarget = null)
    {
        var sep = Path.DirectorySeparatorChar;
        var root = Path.GetPathRoot(full) ?? "";
        string? unknown = null;
        for (var i = root.Length; i < full.Length; i++)
        {
            if (full[i] != sep && full[i] != Path.AltDirectorySeparatorChar) continue;
            var level = full[..i];
            if (level.Length > root.Length && IsLink(level))
            {
                // 目前的資料夾上面的連結是機器層級的（作業系統本來就穿過它才到得了目前的資料夾）
                if (workingDirectory is not null && IsUnder(level, workingDirectory)) continue;
                unknown ??= level;
                // 連到網路上（這一跳或它指向的路徑上任何一跳）：一探就連出去，不往下，而且回報的是**這一個**
                if (IsRemoteLink(level, isRemoteTarget)) return (null, unknown, level);
                continue;
            }
            if (HasGit(level.Length == 0 ? root : level)) return (Trim(level.Length == 0 ? root : level), unknown, null);
        }
        // 路徑本身就是 checkout。最後一段是連結的話只讀它自己的內容（呼叫端照樣把它當連結報），不往裡面探
        if (full.Length > root.Length && !IsLink(full) && HasGit(full)) return (full, unknown, null);
        return (null, unknown, null);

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

    /// <summary>
    /// 往下探這個連結會不會連到網路上（UNC、裝置路徑）。讀連結內容本身不會連出去，往下探才會。讀不到、或跳太多次，也當成會。
    /// </summary>
    /// <remarks>
    /// ⚠ 第五輪審查：只看這一跳的目標不夠。本機的連結可以指向一個**經過**另一個連結的路徑（<c>a → /x/b/c</c>，<c>/x/b → \\server\s</c>），
    ///   目標的字面看起來是本機的，往下探時作業系統一路解到 UNC。所以目標路徑上的每一層都由上往下問一次
    ///   （先確認上面那層不連出去，才碰下面那層），是連結就再照這個規則問它。
    /// <paramref name="isRemoteTarget"/> 只給測試用：Windows 上沒有權限建指向 UNC 的連結，junction 也不能指向網路，
    ///   所以測試拿一個本機的資料夾名字當「網路上」，驗的是逐跳的走法。
    /// </remarks>
    internal static bool IsRemoteLink(string link, Func<string, bool>? isRemoteTarget = null) =>
        LeadsRemote(link, isRemoteTarget ?? IsRemoteTarget, 0);

    private const int MaxLinkHops = 32;

    private static bool LeadsRemote(string link, Func<string, bool> remote, int hops)
    {
        if (hops > MaxLinkHops) return true;   // 連結繞圈或串太長：不知道會到哪裡
        string? target;
        string resolved;
        try
        {
            target = new FileInfo(link).LinkTarget;
            if (target is null) return false;
            if (remote(target)) return true;
            resolved = Trim(Path.GetFullPath(target, Path.GetDirectoryName(link) ?? link));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or PathTooLongException or System.Security.SecurityException)
        {
            return true;
        }
        if (remote(resolved)) return true;

        var sep = Path.DirectorySeparatorChar;
        var root = Path.GetPathRoot(resolved) ?? "";
        for (var i = root.Length; i <= resolved.Length; i++)
        {
            if (i < resolved.Length && resolved[i] != sep && resolved[i] != Path.AltDirectorySeparatorChar) continue;
            var level = resolved[..i];
            if (level.Length <= root.Length) continue;
            if (IsLink(level) && LeadsRemote(level, remote, hops + 1)) return true;
        }
        return false;
    }

    /// <summary>
    /// 連結的目標寫的是網路路徑。先把 <c>/</c> 換成 <c>\</c> 再比（第五輪審查：<c>//?/UNC/server</c> 以前沒認出來）。
    /// Linux 上 <c>//x</c> 其實是本機路徑，當成網路是往拒絕那邊錯。
    /// </summary>
    internal static bool IsRemoteTarget(string target)
    {
        var t = target.Replace('/', '\\');
        return t.StartsWith(@"\\", StringComparison.Ordinal) || t.Contains(@"\UNC\", StringComparison.OrdinalIgnoreCase);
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
