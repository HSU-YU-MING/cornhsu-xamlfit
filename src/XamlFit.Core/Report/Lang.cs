namespace XamlFit.Core.Report;

/// <summary>
/// 報告的語言（主控台與 Markdown）。**JSON、SARIF、MSBuild 診斷、CSV、`--help` 與用法錯誤訊息一律英文**：
/// 給程式讀的輸出不隨設定變（消費端不該需要先知道使用者挑了哪個語言），而用法錯誤是在講旗標本身。
///
/// 形狀與 id 跟 XamlA11y、XamlKeys 的 `Lang` 一致 —— 四支工具的旗標要站在同一個位子。
/// ⚠ 這支**沒有 HTML 報告**，所以翻的是兩種、不是三種；不要為了「對齊」在這裡補一個 HTML 寫手。
/// </summary>
public sealed record Lang(string Id)
{
    public static readonly Lang En = new("en");
    public static readonly Lang ZhHant = new("zh-Hant");

    /// <summary>認不得的 id 回 null，呼叫端轉成 exit 2 —— 不要默默退回英文，那會讓使用者以為翻譯沒做。</summary>
    public static Lang? ById(string id) => id switch { "en" => En, "zh-Hant" => ZhHant, _ => null };
    public static string Ids => "en, zh-Hant";

    public bool IsZh => Id == "zh-Hant";

    public string T(string en, string zh) => IsZh ? zh : en;

    /// <summary>一筆 finding 的 `Warning`（由分析器組一次，翻譯不進規則）。</summary>
    public string Message(string m) => IsZh ? Zh.Message(m) : m;

    /// <summary>報告裡工具自己的句子（摘要、提示、不可信的理由、Markdown 的欄名與標題）。</summary>
    public string Note(string n) => IsZh ? Zh.Note(n) : n;
}
