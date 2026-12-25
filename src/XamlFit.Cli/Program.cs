using XamlFit.Cli;

// XamlFit CLI —— XAML 文字容納度的靜態稽核。
//
// 子指令從第一天就存在（規畫書 §4.7）：
//   xamlfit fonts export     產生度量檔
//   xamlfit fonts list       列出度量檔裡有哪些字型
//   xamlfit budget <root>    匯出每個字串的像素預算（翻譯之前）
//   xamlfit check  <root>    拿真實譯文量，CI 守門（翻譯之後）
//
// 退出碼契約（1.0 凍結）：
//   0 通過 ／ 1 找到違規 ／ 2 用法、設定或輸入檔錯誤 ／ 3 結果不可信
//
// ⚠ exit 3 是本工具的核心防線：可量測比例低於下限時，「沒找到問題」這句話不可信。
//   把它當成 0 放行，就是謊報健康。

// ⚠ 輸出一律 UTF-8（不帶 BOM）。報告裡印的是使用者自己的介面文字 —— 中日韓、希臘文、表情符號。
//   .NET 在 Windows 上被導向（管線、CI、檔案）時用系統字碼頁：繁中 Windows 是 Big5，
//   實跑 QuillNest 時每一句中文與破折號都變成亂碼。GitHub Actions 的 log 也是 UTF-8。
try { Console.OutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false); }
catch (IOException) { }   // 沒有主控台（例如服務）時設不了：照原樣輸出

if (args.Length == 0)
{
    Usage.Print(Console.Out);
    return 2;
}

switch (args[0])
{
    case "-h" or "--help" or "help":
        Usage.Print(Console.Out);
        return 0;

    case "--version":
        Console.WriteLine(CommonOptions.ToolVersion());
        return 0;

    // --rules（四件套對齊）：印規則目錄就走，不量任何東西，所以不需要專案路徑。
    // 刻意是旗標不是子指令 —— 另外三支的第一個位置參數是掃描根，裸的 rules 關鍵字會跟
    // 同名資料夾撞；這支雖然有子指令，但四支要同一個寫法才叫站在同一個位子。
    // ⚠ 安全邊界（tight 的門檻）可以用設定檔改，但這裡刻意不讀設定檔：讀了就要先要一個
    //   專案路徑才知道讀哪一份，而這個旗標存在的意義就是「還不知道要掃什麼的時候可以問」。
    //   所以印的是預設值，並且講明它可以被設定檔改。
    // ⚠ 這裡收 --lang，而且只收它：目錄是雙語的（0.14 只有英文）。形狀照 XamlA11y 的
    //   `rules [--lang …]` —— 四支要同一個寫法。
    case "--rules":
        {
            var ids = XamlFit.Core.Report.Lang.Ids;
            if (args.Length > 1 && args[1] != "--lang")
            {
                // 悄悄忽略更糟：打 `--rules check x` 的人會以為順便檢查了
                Console.Error.WriteLine($"--rules prints the rule catalogue and measures nothing -- drop {XamlFit.Core.Report.CheckDiagnostics.ConsoleSafe(string.Join(" ", args[1..]))}");
                return 2;
            }
            // 認不得的代號是用法錯誤，不是默默退回英文 —— 那會讓使用者以為翻譯沒做
            var rulesLang = args[1..] switch
            {
                [] => XamlFit.Core.Report.Lang.En,
                ["--lang", var id] => XamlFit.Core.Report.Lang.ById(id),
                _ => null,
            };
            if (rulesLang is null)
            {
                Console.Error.WriteLine($"usage: xamlfit --rules [--lang {ids.Replace(", ", "|", StringComparison.Ordinal)}]");
                return 2;
            }
            XamlFit.Core.Analysis.Rules.Print(Console.Out, new CommonOptions().MarginPercent, rulesLang);
            return 0;
        }

    case "fonts":
        return FontsCommand.Run(args[1..]);

    case "budget":
        return BudgetCommand.Run(args[1..]);

    case "check":
        return CheckCommand.Run(args[1..]);

    case "resources":
        return ResourcesCommand.Run(args[1..]);

    case "screen":
        return ScreenCommand.Run(args[1..]);

    // 四件套對齊：第二個入口的共同寫法是**旗標**，因為另外三支只能是旗標 —— XamlContrast 與
    // XamlKeys 的第一個位置參數是掃描根，裸的 screen 關鍵字會跟同名資料夾撞，而命令列語法是
    // XamlContrast 1.x 的凍結面，它永遠加不了子指令。這支的子指令先有、不能拿掉，所以是加別名
    // 不是改名（跟 --rules 同一個處理）。
    // ⚠ 以 - 開頭的字永遠不可能是子指令名，所以這一格不會跟任何東西撞。
    // ⚠ 傳 args 而不是 args[1..]：--screen 本身就是 ScreenCommand 要解析的那個旗標。
    case "--screen":
        return ScreenCommand.Run(args);

    default:
        Console.Error.WriteLine($"unknown command: {XamlFit.Core.Report.CheckDiagnostics.ConsoleSafe(args[0])}");
        Console.Error.WriteLine("run 'xamlfit --help' for usage");
        return 2;
}
