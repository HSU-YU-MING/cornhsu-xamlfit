using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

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
        var walk = new LinkWalk(ReadLink, isRemoteTarget ?? IsRemoteTarget, workingDirectory);   // 整條路共用一份工作量上限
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
                if (walk.Physical(level) is null) return (null, unknown, level);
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

    /// <summary>
    /// Attack-surface gate F101: the outermost folder above <paramref name="path"/> (or the path itself) that holds a
    /// <c>.git</c> folder or file, as <see cref="CheckoutAbove"/> finds it for <see cref="FirstLink"/> (links above the
    /// current folder are the machine's); null when there is none or the path is not valid.
    /// </summary>
    public static string? CheckoutOf(string path) => CheckoutOf(path, Directory.GetCurrentDirectory());

    internal static string? CheckoutOf(string path, string workingDirectory)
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
        return CheckoutAbove(full, cwd).Checkout;
    }

    /// <summary>
    /// 操作者在命令列點名的**輸入檔**（<c>--baseline</c>、<c>--config</c>、<c>--metrics</c>、<c>fonts list --metrics</c>、
    /// <c>--screen</c>、<c>--expect-fingerprint</c>、<c>--expectations</c>）經過的第一個符號連結；不用擋就 null。
    /// </summary>
    /// <remarks>
    /// ⚠ 2026-12-26 攻擊面分析 F201–F204：這些檔以前一個都沒問。檔名是操作者給的，檔案本身卻常在 checkout 裡
    ///   （README 的範例 <c>baseline: xamlfit-baseline.json</c>、版控裡的情境清單）—— PR 把它換成連結，工具就讀 runner 上
    ///   別的檔（<c>/dev/zero</c> 吃光記憶體、指向 UNC 的連結讓 Windows 拿 runner 的身分去驗證）。
    /// ⚠ 規則跟掃描根、<c>--resx</c>、報告輸出同一條（<see cref="FirstLink"/>，類別說明），只多一件事：路徑**整個不在**
    ///   掃描根、目前的資料夾、它所在的 checkout 裡面時不查 —— 那種連結不是 repo 放的，照舊跟著走（維護者 2026-12-26 定的）。
    ///   在掃描根底下（掃描根不在目前的資料夾裡、也沒有 <c>.git</c> 時）從掃描根以下每一層都查：掃描根本身已經查過了。
    /// </remarks>
    public static string? InputLink(string path, string? scanRoot) => InputLinkFrom(path, scanRoot, Directory.GetCurrentDirectory());

    internal static string? InputLinkFrom(string path, string? scanRoot, string workingDirectory)
    {
        var underRoot = scanRoot is not null && IsInside(scanRoot, path);
        if (!underRoot && !IsInside(workingDirectory, path) && CheckoutOf(path, workingDirectory) is null) return null;
        return FirstLinkFrom(path, workingDirectory) ?? (underRoot ? FirstLinkUnder(path, scanRoot!) : null);
    }

    /// <summary>
    /// Attack-surface gate F101: whether <paramref name="path"/>, made absolute, is <paramref name="top"/> or lies under it
    /// (compared as text after normalisation; case-insensitive on Windows). A path that is not valid is not inside.
    /// </summary>
    public static bool IsInside(string top, string path)
    {
        try
        {
            return IsUnder(Trim(Path.GetFullPath(top)), Trim(Path.GetFullPath(path)));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException
                                       or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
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
    /// 往下探這個連結會不會連到網路上（UNC、裝置路徑、網路磁碟機）。讀連結內容本身不會連出去，往下探才會。
    /// 讀不到、連結太多、解析方式有兩種答案，也當成會（往拒絕那邊錯）。
    /// </summary>
    /// <remarks>
    /// <paramref name="isRemoteTarget"/> 只給測試用：Windows 上沒有權限建指向 UNC 的連結，junction 也不能指向網路，
    ///   所以測試拿一個本機的資料夾名字當「網路上」，驗的是逐跳的走法。
    /// </remarks>
    internal static bool IsRemoteLink(string link, Func<string, bool>? isRemoteTarget = null) =>
        new LinkWalk(ReadLink, isRemoteTarget ?? IsRemoteTarget, null).Physical(link) is null;

    /// <summary>
    /// 連結裡存的目標。Windows 上讀原始的 reparse 資料，不用 <see cref="FileSystemInfo.LinkTarget"/>
    /// （第七輪審查：.NET 會把 NT 路徑「整理」成 Win32 的樣子，<c>\??\unc\server\share</c> 這種小寫的、<c>\??\Global\Z:</c>
    /// 這種別名，整理完看起來像相對路徑或本機路徑，作業系統卻照樣連到網路上）。
    /// </summary>
    internal static string? ReadLink(string path) => OperatingSystem.IsWindows() ? WindowsLinkTarget(path) : new FileInfo(path).LinkTarget;

    /// <summary>
    /// 把 reparse 資料裡的絕對目標（NT 路徑）換成這裡判得動的寫法：只有 <c>\??\X:\…</c> 換成 <c>X:\…</c>
    /// （之後再問那顆磁碟是不是本機的），其他一律原樣交回去 —— <see cref="IsRemoteTarget"/> 把它們都當成網路上。
    /// </summary>
    internal static string FromNtTarget(string substitute)
    {
        if (substitute.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            var rest = substitute[4..];
            if (rest.Length >= 2 && char.IsAsciiLetter(rest[0]) && rest[1] == ':' && (rest.Length == 2 || rest[2] == '\\'))
                return rest.Length == 2 ? rest + @"\" : rest;
        }
        return substitute;
    }

    private const uint ReparseTagSymlink = 0xA000000C, ReparseTagMountPoint = 0xA0000003;

    private static string? WindowsLinkTarget(string path)
    {
        var attrs = new FileInfo(path).Attributes;   // 不存在時是 -1；不跟最後一層的連結
        if ((int)attrs == -1 || !attrs.HasFlag(FileAttributes.ReparsePoint)) return null;
        using var handle = CreateFileW(path, 0, 7 /* 讀、寫、刪都共用 */, IntPtr.Zero, 3 /* OPEN_EXISTING */,
                                       0x00200000 /* OPEN_REPARSE_POINT */ | 0x02000000 /* BACKUP_SEMANTICS */, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error is 2 or 3) return null;   // 找不到
            throw new IOException($"cannot open {path} (Win32 error {error})");
        }
        var buffer = new byte[16 * 1024];
        if (!DeviceIoControl(handle, 0x000900A8 /* FSCTL_GET_REPARSE_POINT */, IntPtr.Zero, 0, buffer, buffer.Length, out var got, IntPtr.Zero))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == 4390) return null;   // 不是 reparse point
            throw new IOException($"cannot read the reparse data of {path} (Win32 error {error})");
        }
        var tag = BitConverter.ToUInt32(buffer, 0);
        if (tag != ReparseTagSymlink && tag != ReparseTagMountPoint) return null;   // 跟 LinkTarget 一樣：只有符號連結與 junction 算連結
        var start = tag == ReparseTagSymlink ? 20 : 16;
        int offset = BitConverter.ToUInt16(buffer, 8), length = BitConverter.ToUInt16(buffer, 10);
        if (got < start || start + offset + length > got) throw new IOException($"malformed reparse data in {path}");
        var substitute = Encoding.Unicode.GetString(buffer, start + offset, length);
        var relative = tag == ReparseTagSymlink && (BitConverter.ToUInt32(buffer, 16) & 1) != 0;   // SYMLINK_FLAG_RELATIVE
        return relative ? substitute : FromNtTarget(substitute);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    /// <summary>
    /// 照作業系統的方式把一個路徑一段一段走成實體路徑，途中每一個連結的目標都先問過才往下走。
    /// </summary>
    /// <remarks>
    /// 2026-12-25 PR #76 第五、六輪自動審查，每一條都是一個實際放得過去的寫法：
    /// <list type="bullet">
    /// <item>**目標路徑上的每一層也要走**：<c>a → /x/b/c</c>、<c>/x/b → \\server\s</c>，只看第一跳的字面看不出來。</item>
    /// <item>**相對的目標對著實體的資料夾解，不是寫出來的那個**：經過 <c>hop → /r/a/b/mid</c> 之後，<c>mid/x → ../s</c>
    ///   指的是 <c>/r/a/b/s</c>，照寫出來的 <c>hop/x</c> 解會得到 <c>/r/s</c>。所以 <c>..</c> 在走的時候才套到目前的實體路徑上。</item>
    /// <item>**<c>..</c> 兩種解法都問**：POSIX 在實體路徑上退一層，.NET 的 <c>GetFullPath</c>（與 Windows 處理相對連結時）照字面先消掉。
    ///   兩種都要不連出去；兩種走到不同的地方時不知道作業系統會用哪一個，當成會連出去。</item>
    /// <item>**限的是總工作量，不是深度**：每個連結只問一次（快取），整條路最多 <see cref="MaxLinks"/> 個不同的連結。
    ///   只限深度的話，每一層的目標都經過下一層兩次，32 層就是 2^32 次。</item>
    /// <item>**相對的目標也對著寫出來的那個資料夾解**（第七輪審查）：Windows 處理相對的符號連結時，可能用的是開檔時寫的路徑
    ///   （junction 留著沒換），而不是實體的。所以實體、寫出來的兩個資料夾，各配兩種 <c>..</c> 的解法，四個答案都要不連出去、
    ///   而且要一樣。代價：Linux 不會用寫出來的那個，所以「經過連結之後，相對的目標用 <c>..</c> 爬出那個連結」在 Linux 上也會被拒。</item>
    /// <item>**穿過連結之後的 <c>..</c> 一律拒絕**（第八輪審查）：作業系統可以拿的基準不只實體、寫出來的兩種
    ///   （還有連結目標字面接起來的那一個），一個一個追會漏，所以不追了。</item>
    /// <item>**Windows 會改寫的路徑段一律拒絕**（第八輪審查）：結尾是 <c>.</c> 或空白、或是保留的裝置名（CON、NUL、COM1…）。
    ///   Win32 開檔時會改寫它們，而連結裡存的 NT 路徑不會 —— 驗的那一個跟作業系統開的那一個可能不是同一個。</item>
    /// </list>
    /// <paramref name="trustedUnder"/>：在這個資料夾上面（含它自己）的連結是機器層級的（作業系統本來就穿過它才到得了目前的資料夾），
    /// 照走、不問它連不連出去。
    /// </remarks>
    internal sealed class LinkWalk(Func<string, string?> readLink, Func<string, bool> isRemoteTarget, string? trustedUnder)
    {
        internal const int MaxLinks = 64;
        private int _links;
        private readonly Dictionary<string, string?> _seen =
            new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        /// <summary>讀了幾次連結內容（測試用：確認同一個連結不會被問很多次）。</summary>
        internal int Reads { get; private set; }

        /// <summary>這個完整路徑的實體路徑；走到它會碰到網路上的位置（或不知道會不會）→ null。</summary>
        internal string? Physical(string path) => Walk(path, 0);

        private string? Walk(string abs, int depth)
        {
            if (depth > MaxLinks || !Path.IsPathFullyQualified(abs)) return null;
            var root = Path.GetPathRoot(abs);
            if (string.IsNullOrEmpty(root)) return null;
            string cur = root, written = root;
            foreach (var seg in abs[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                                                          StringSplitOptions.RemoveEmptyEntries))
            {
                if (seg == ".") continue;
                if (OperatingSystem.IsWindows() && seg != ".." && Win32Rewrites(seg)) return null;
                if (seg == "..")
                {
                    // 已經穿過一個連結：作業系統退的是哪一層（實體的、寫出來的、連結目標字面的）不只一種答案，一律當成會連出去
                    if (!string.Equals(cur, written, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                        return null;
                    cur = Path.GetDirectoryName(cur) ?? cur;
                    written = Path.GetDirectoryName(written) ?? written;
                    continue;
                }
                var next = Path.Join(cur, seg);
                var writtenNext = Path.Join(written, seg);
                var key = next + "\0" + writtenNext;
                if (!_seen.TryGetValue(key, out var physical))
                {
                    physical = Follow(next, writtenNext, depth);
                    _seen[key] = physical;
                }
                if (physical is null) return null;
                cur = physical;
                written = writtenNext;
            }
            return cur;
        }

        /// <summary><paramref name="next"/> 不是連結就是它自己；是連結就是它指到的實體路徑；會連出去或不知道 → null。</summary>
        private string? Follow(string next, string writtenNext, int depth)
        {
            string? target;
            try
            {
                Reads++;
                target = readLink(next);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                           or PathTooLongException or System.Security.SecurityException)
            {
                return null;
            }
            if (target is null) return next;
            if (++_links > MaxLinks) return null;

            var trusted = trustedUnder is not null && IsUnder(next, trustedUnder);
            if (!trusted && isRemoteTarget(target)) return null;
            if (Path.IsPathRooted(target) && !Path.IsPathFullyQualified(target)) return null;   // 磁碟相對（\x、C:x）：不知道是哪一顆
            // 每一種解法的答案：絕對的目標一個起點；相對的對著實體、寫出來的兩個資料夾，各配實體、字面兩種 `..`
            var starts = Path.IsPathFullyQualified(target)
                ? new[] { target }
                : new[] { Path.Join(Path.GetDirectoryName(next) ?? next, target), Path.Join(Path.GetDirectoryName(writtenNext) ?? writtenNext, target) };
            var answers = new List<string?>();
            try
            {
                foreach (var joined in starts.Distinct())
                {
                    answers.Add(Walk(joined, depth + 1));
                    answers.Add(Walk(Path.GetFullPath(joined), depth + 1));
                }
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
            if (trusted) return answers.FirstOrDefault(a => a is not null) ?? starts[0];   // 機器層級的：照走，答案以作業系統實際用的為準
            if (answers.Any(a => a is null || isRemoteTarget(a))) return null;
            var cmp = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            return answers.Select(a => Trim(a!)).Distinct(cmp).Count() == 1 ? answers[0] : null;
        }
    }

    /// <summary>
    /// 連結的目標可能連到網路上。先把 <c>/</c> 換成 <c>\</c> 再比（<c>//?/UNC/server</c>）。
    /// Windows 上用允許清單（第六輪審查：拒絕清單漏掉 <c>GLOBALROOT</c>、裝置路徑、對應成磁碟機代號的網路分享）：
    /// 只有相對路徑、與本機磁碟（固定、卸除式、光碟、RAM）的磁碟機代號路徑算本機；其他裝置路徑一律當成網路。
    /// Linux 上 <c>//x</c> 其實是本機路徑，當成網路是往拒絕那邊錯。
    /// </summary>
    internal static bool IsRemoteTarget(string target)
    {
        var t = target.Replace('/', '\\');
        if (t.StartsWith(@"\\?\", StringComparison.Ordinal) || t.StartsWith(@"\??\", StringComparison.Ordinal)
            || t.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            var rest = t[4..];
            return !(OperatingSystem.IsWindows() && IsDrivePath(rest) && IsLocalDrive(rest[0]));
        }
        if (t.StartsWith(@"\\", StringComparison.Ordinal)
            || t.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase)
            || t.Contains(@"\UNC\", StringComparison.OrdinalIgnoreCase)
            || t.Contains("GLOBALROOT", StringComparison.OrdinalIgnoreCase)) return true;
        return OperatingSystem.IsWindows() && IsDrivePath(t) && !IsLocalDrive(t[0]);

        static bool IsDrivePath(string p) => p.Length >= 2 && char.IsAsciiLetter(p[0]) && p[1] == ':';
    }

    /// <summary>
    /// Win32 開檔時會改寫的路徑段：結尾是 <c>.</c> 或空白，或是保留的 DOS 裝置名（不分大小寫、可以帶副檔名、名稱後面可以有空白）。
    /// </summary>
    internal static bool Win32Rewrites(string segment)
    {
        if (segment is "." or "..") return false;
        if (segment.EndsWith('.') || segment.EndsWith(' ')) return true;
        var dot = segment.IndexOf('.');
        var name = (dot < 0 ? segment : segment[..dot]).TrimEnd(' ');
        return name.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" or "CLOCK$"
            || (name.Length == 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase))
                && "123456789\u00B9\u00B2\u00B3".Contains(name[3]));
    }

    /// <summary>這個磁碟機代號是本機的磁碟（網路磁碟機、沒有這顆、讀不到 → 不是）。</summary>
    internal static bool IsLocalDrive(char letter)
    {
        try
        {
            return new DriveInfo(letter.ToString()).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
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
