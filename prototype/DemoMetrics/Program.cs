// 產生 samples/demo/xamlfit.fonts.json —— 示範專案與 CI 用的度量檔。
//
// 為什麼不用真的字型：
//   - CI 跑在 Linux，沒有 Segoe UI；拿「機器上剛好有的字型」會讓斷言隨機器變動。
//   - 商用字型的度量不散布（見 THIRD-PARTY-NOTICES.md）。
//
// 所以這裡造一支叫 "XamlFit Demo Sans" 的字型，涵蓋 Latin-1（含德文的 ä ö ü ß），
// 寬度用一張固定的表，確定性、跨平台、沒有授權問題。
//
// 重產：dotnet run --project prototype/DemoMetrics -- samples/demo/xamlfit.fonts.json
//
// 加 --corpus 改產語料比對用的那一份（samples/corpus/xamlfit.fonts.json）：**同一張寬度表**，
// 只是把名牌換成語料實際寫在 XAML 裡的家族名（Segoe UI 那些）。
//   dotnet run --project prototype/DemoMetrics -- samples/corpus/xamlfit.fonts.json --corpus
//
// 為什麼要換名牌：語料專案寫的是 Segoe UI，而這支合成字型叫 "XamlFit Demo Sans"，
// 名字對不上 → 每個文字位置都卡在「no metrics for font family」→ 量得出來 0 筆、
// 解析率 0%。**凍一張全 0 的表跟凍一張乾淨的表長得一模一樣**，那是 XamlA11y 坑 98 的形狀。
//
// ⚠ 換了名牌之後量出來的像素是**編的**，不是那些專案真的會顯示的寬度。它守的是
//   「分析有沒有變」，不是「數字對不對」。跟真字型綁在一起的那一層（字距表、
//   阿拉伯文與印度系文字的叢集、合成粗體的 0.02 em、Display 模式的 hdmx）**守不到** ——
//   那一層靠單元測試與 prototype/WpfOracle，別把凍住的語料表當成也守了它。
//
// ⚠ 日期釘死不用今天：重產要能逐位元組相同，不然每跑一次版控就多一筆無意義的差異。

using XamlFit.Core.Fonts;

var corpus = args.Contains("--corpus");
var outPath = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "xamlfit.fonts.json";

// 語料（docs/corpus.tsv 的 55 個專案）實際在 XAML 裡寫到的家族名。
// 怎麼來的：拿示範專案那份度量跑一次語料，把「no metrics for font family 'X'」這條理由
// 列出來的 X 全部收進來，再跑一次到這條理由不再出現為止（2026-12-16 做的）。
// ⚠ 語料加了新專案、而它寫了一個不在這張表上的家族時，那條理由會重新出現在
//   docs/corpus-reasons.tsv 上 —— 那是**該看到的差異**，不是壞掉。
string[] corpusFamilies =
[
    "Segoe UI", "Segoe UI Variable Text", "Segoe UI Variable Small", "Segoe UI Variable Display",
    "Segoe UI Semilight", "Arial", "Tahoma", "Verdana", "Consolas", "Courier New",
    "Trebuchet MS", "Lucida Sans", "Palatino Linotype", "Myriad Pro", "Titillium Web",
    "MiSans", "Microsoft YaHei", "MS Gothic",
];

const int UnitsPerEm = 1000;

// 每個字符的前進寬度（千分之一 em）。數字刻意模仿一般無襯線 UI 字型的比例：
// i/l/t 窄、m/w/W 寬、數字等寬、CJK 全形。
static int AdvanceOf(int cp) => cp switch
{
    ' ' => 260,
    'i' or 'j' or 'l' or '!' or '|' or '.' or ',' or ':' or ';' or '\'' => 240,
    'f' or 'r' or 't' or '(' or ')' or '[' or ']' or '/' => 330,
    'I' => 280,
    'm' => 870,
    'w' or 'M' or 'W' => 800,
    >= '0' and <= '9' => 560,
    >= 'a' and <= 'z' => 540,
    >= 'A' and <= 'Z' => 620,
    0x00DF => 560,                        // ß
    >= 0x00C0 and <= 0x00DE => 620,       // 大寫附加符號
    >= 0x00E0 and <= 0x00FF => 540,       // 小寫附加符號
    >= 0x2000 and <= 0x206F => 400,       // 一般標點（— 「 」 …）
    >= 0x4E00 and <= 0x9FFF => 1000,      // 中日韓統一表意文字：全形
    >= 0x3000 and <= 0x303F => 1000,      // 中日韓標點
    _ => 500,
};

var ranges = new List<AdvanceRange>();
int rs = -1, re = -1, ra = -1;

void Flush() { if (rs >= 0) ranges.Add(new AdvanceRange(rs, re, ra)); }

// 涵蓋：ASCII、Latin-1 補充、一般標點、常用中日韓
foreach (var (from, to) in new[] { (0x20, 0xFF), (0x2010, 0x203A), (0x3000, 0x303F), (0x4E00, 0x9FFF) })
{
    for (var cp = from; cp <= to; cp++)
    {
        var adv = AdvanceOf(cp);
        if (rs >= 0 && cp == re + 1 && adv == ra) { re = cp; continue; }
        Flush();
        rs = re = cp;
        ra = adv;
    }
}
Flush();

var families = corpus ? corpusFamilies : ["XamlFit Demo Sans"];

// ⚠ 示範那一份的字面清單不要動 —— samples/demo/xamlfit.fonts.json 已經在版控裡，
//   多一個字面就等於換掉示範專案的固定裝置，而 verify-demo.sh 的計數是釘在它上面的。
//   語料那一份多一個 300（WinUI 與 Segoe UI Variable 真的會寫 Light）。
(int, FontStyleKind)[] weights = corpus
    ?
    [
        (300, FontStyleKind.Normal), (400, FontStyleKind.Normal), (600, FontStyleKind.Normal),
        (700, FontStyleKind.Normal), (400, FontStyleKind.Italic),
    ]
    :
    [
        (400, FontStyleKind.Normal), (600, FontStyleKind.Normal),
        (700, FontStyleKind.Normal), (400, FontStyleKind.Italic),
    ];

var faces = new List<FontMetrics>();
foreach (var family in families)
foreach (var (weight, style) in weights)
{
    faces.Add(new FontMetrics
    {
        Family = family,
        Weight = weight,
        Style = style,
        UnitsPerEm = UnitsPerEm,
        Ascender = 800,
        Descender = -200,
        LineGap = 0,
        DefaultAdvance = 500,
        // 粗體略寬，斜體同寬 —— 跟真實字型的行為一致
        Ranges = weight >= 600
            ? [.. ranges.Select(r => r with { Advance = (int)(r.Advance * 1.04) })]
            : ranges,
    });
}

// 語料那一份的日期釘死：重產要逐位元組相同，不然每跑一次版控就多一筆無意義的差異。
// 示範那一份照舊用今天 —— 它已經在版控裡（generatedOn 是 2026-11-14），改成釘死
// 只會讓「重產一次看看」多出一筆跟這次無關的差異。
var file = MetricsFile.FromMetrics(faces, "demo-generator",
    corpus ? new DateOnly(2026, 12, 16) : DateOnly.FromDateTime(DateTime.Now));
file.Note = corpus
    ? "SYNTHETIC metrics for the corpus comparison (scripts/corpus-run.sh). The widths are the " +
      "demo font's, filed under the family names the corpus writes in its XAML so that the " +
      "measurement path is exercised; they are NOT the widths those projects really display. " +
      "Not derived from any real font; no font software is involved. " +
      "Regenerate with prototype/DemoMetrics -- <path> --corpus."
    : "Synthetic font metrics for the XamlFit demo and CI. Not derived from any real font; " +
      "no font software is involved. Regenerate with prototype/DemoMetrics.";

var dir = Path.GetDirectoryName(Path.GetFullPath(outPath));
if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
File.WriteAllText(outPath, file.ToJson());

Console.WriteLine($"wrote {outPath} ({faces.Count} faces, {families.Length} famil{(families.Length == 1 ? "y" : "ies")}, " +
                  $"{ranges.Count} ranges, {new FileInfo(outPath).Length / 1024.0:F0} KB)");
