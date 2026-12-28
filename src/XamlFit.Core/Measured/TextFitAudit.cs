using XamlFit.Core.Fonts;

namespace XamlFit.Core.Measured;

/// <summary>畫面量測入口判得出來的兩種違規。兩種都是**觀測到的或重算出來的事實**，沒有 warn 這一級。</summary>
public enum MeasuredFitKind
{
    /// <summary>匯出端在真的畫面上看到文字被切掉，而情境清單說這裡不准切。</summary>
    TextClipped,
    /// <summary>文字比它的框寬，而且沒有被切 —— WPF 讓它溢出去疊到隔壁
    /// （坑 72：溢出不等於被裁，這一類連執行期的 IsTextTrimmedChanged 都不會觸發）。</summary>
    TextOverflows,
    /// <summary>情境清單說這個控制項是單行（<c>singleLine: true</c>），匯出端卻看到它排成好幾行
    /// （排版後的 <c>lineCount</c> 大於 1，或字串本身帶了換行）。**觀測到的事實**，跟被切掉同一級。</summary>
    TextWrapped,
}

/// <summary>判不出來的理由。**每一種都要計數、都不擋門**（憲法第 2 條）。</summary>
public enum FitGapReason
{
    /// <summary>這個控制項沒有 <c>text</c> 那一段 —— 共用格式 1.9：這個匯出端不量文字，
    /// <b>不是</b>量了沒量到。</summary>
    NoTextSection,
    /// <summary>情境清單沒宣告這個控制項，所以「這裡可不可以切」不知道。</summary>
    NoPolicy,
    /// <summary>
    /// 匯出端說裝得下，但這支工具對不了帳（缺字、複雜文字系統、度量檔裡沒有那支字型、沒有度量檔），
    /// 所以**不採信「裝得下」**。
    ///
    /// ⚠ 這一條的方向是刻意不對稱的：匯出端說「切了」或「比框寬」時照報（錯了頂多誤報一筆），
    /// 說「沒事」時不採信（錯了就是漏報，而漏報的代價是上線被德文撐爆）。
    /// 這個 repo 的憲法第 2 條與「不完整的數字比沒有數字危險，因為它錯在『看起來裝得下』那一邊」是同一條。
    /// </summary>
    UnverifiedFit,

    /// <summary>
    /// 這段字會換行，而「最後一行看不看得見」需要**可用高度**，而這份紀錄沒有帶那一格。
    ///
    /// ⚠ 格式 1.5 起有 <c>text.availableHeight</c>（選填），兩支產出端也都寫了 —— 所以這一條
    /// 現在只在「舊的紀錄」或「說不出那個數字的產出端」上出現，不再是每一筆換行的字都落到這裡。
    /// 帶了那一格的走 <see cref="MeasuredHeightViolation"/>。
    ///
    /// ⚠ 這一條取代的是一句假話。以前換行又沒被切就 <c>Decided++</c>（通過），而 2026-12-10 拿真的
    /// WPF 量過：宣告 <c>Height="40"</c> 的 TextBlock，8 行字排出來 <c>ActualHeight</c> 還是 121.92
    /// （整段文字的高度），<c>DesiredSize</c> 才是 40，而且 glyph 一個都沒少 —— 也就是
    /// <b><c>clipped</c> 是 false、字卻掉在框外面</b>（外層要是會裁就整段看不見）。所以「沒被切」
    /// 完全不代表放得下，跟單行的坑 72 是同一回事。
    ///
    /// ⚠ 為什麼不改成自己算：<c>lineCount × 行高 == actualHeight</c> 是**恆等式**（實測每一案都相等，
    /// 因為 <c>actualHeight</c> 就是文字自己的高度，不是框的高度），拿這兩個相減永遠得到 0。
    /// 所以**沒有那一格的時候照舊落到這裡**，不要拿 <c>actualHeight</c> 去湊一個答案。
    /// </summary>
    UnverifiedHeight,

    /// <summary>
    /// 真的被切了，但這個控制項自己的寬度裝得下 —— 切它的是外層容器，而畫面資料裡沒有外層是誰。
    ///
    /// ⚠ 這一條刻意**不報成這個控制項的違規**：報了就是叫人去加寬一個本來就夠寬的按鈕，
    /// 而真正要改的地方在別處。這個 repo 最糟的失敗不是漏報，是叫人改錯地方（開工指令 §2 的驗收表：
    /// 「只能證明局部寬度足夠時列待確認」）。它會被數出來，所以不會從報告裡消失。
    /// </summary>
    ClippedElsewhere,

    /// <summary>
    /// 情境清單說這裡要單行，但這份紀錄說不出它排成幾行（<c>lineCount</c> 是 0：匯出端沒排出任何一行）。
    ///
    /// ⚠ **不要猜成 1 行**。「單行」這條政策要的是觀測到的行數；拿不到就是不知道（憲法第 2 條），
    /// 照「工具沒看到」計數、不算判過。猜 1 的話，一個根本沒畫出來的控制項會被當成「確實是單行」而通過。
    /// </summary>
    UnknownLineCount,
}

/// <summary>一筆違規。<b>沒有 File／Line</b>：實測資料沒有原始碼位置，拿 <c>""</c>／<c>0</c> 填就是說謊
/// （消費端分不出「這筆沒有來源位置」跟「這筆在第 0 行」）。定位是情境、控制項與語言。</summary>
public sealed record MeasuredFitViolation(MeasuredFitKind Kind, string Screen, string Language, string ControlId,
    string Text, double NeedsPx, double ActualWidth, bool MultiLine, bool WidthVerified)
{
    /// <summary>排成幾行（<see cref="MeasuredFitKind.TextWrapped"/> 才有意義）：排版後的行數與字串本身的行數取大的。</summary>
    public int Lines { get; init; } = 1;

    /// <summary>溢出多少 DIP。多行的字沒有這個數字（它會換行，寬度相減沒有意義）。</summary>
    public double? OverflowPx => MultiLine ? null : Math.Round(NeedsPx - ActualWidth, 2);
}


/// <summary>
/// 一筆**高度**違規：這段字排出來比它看得到的高度還高，所以最後一行（或好幾行）落在看得到的範圍外面。
///
/// ⚠ 刻意跟 <see cref="MeasuredFitViolation"/> 分開，不共用那個記錄：那邊的欄位叫
/// <c>NeedsPx</c>／<c>ActualWidth</c>，把一個高度塞進叫「寬」的欄位就是說謊 ——
/// 同這個入口「沒有 File／Line 就不要拿 0 填」那條。兩種違規印出來的話也不一樣。
///
/// ⚠ 這兩個數字**都是觀測**（匯出端在真的視窗上量的），不是它自己算的，所以不必像
/// <c>requiredWidth</c> 那樣先對帳 —— 這支工具沒有「重算一段字會排成幾行」的能力，
/// 要是硬算就是拿推論冒充觀測。
/// </summary>
public sealed record MeasuredHeightViolation(string Screen, string Language, string ControlId, string Text,
    double TextHeightPx, double AvailableHeightPx, int LineCount, bool Clipped)
{
    /// <summary>超出看得到的範圍多少 DIP。</summary>
    public double BeyondPx => Math.Round(TextHeightPx - AvailableHeightPx, 2);
}
/// <summary>判不出來的一處。</summary>
public sealed record FitGapSite(FitGapReason Reason, string Screen, string ControlId);

/// <summary>
/// 量測對不上帳的一處 —— 這會讓整個結果不可信（exit 3），不是一筆違規。
///
/// ⚠ 這是這個入口最重要的一條。匯出端送來的 <c>requiredWidth</c> 是**它自己算的**，它算錯沒人會發現；
/// 直接拿來相減就是把這支工具變成減法機器。所以同一筆資料要帶足以重算的原料（字串、字型家族、字級、
/// 字重、字型替代後真正用到的家族），用這個 repo 自己的度量表（<c>xamlfit.fonts.json</c>）重算一次，
/// 差太多就說對不上，不要靜默採信（開工指令 §2 第 4 點）。
/// </summary>
public sealed record MeasurementDisagreement(string Screen, string ControlId, string Text,
    double ExporterWidth, double RecomputedWidth, double TolerancePx)
{
    public double DifferencePx => Math.Round(Math.Abs(ExporterWidth - RecomputedWidth), 2);
}

/// <summary>一次畫面量測稽核的結果。</summary>
public sealed class MeasuredFitResult
{
    public List<MeasuredFitViolation> Violations { get; } = [];

    /// <summary>高度違規：字比看得到的高度還高。跟寬度那一批分開列，因為印出來的數字是另一回事。</summary>
    public List<MeasuredHeightViolation> HeightViolations { get; } = [];
    public List<FitGapSite> Gaps { get; } = [];
    public List<MeasurementDisagreement> Disagreements { get; } = [];

    /// <summary>被情境清單允許、而且真的切了的位置。**不是違規，但要數出來** ——
    /// 「這裡可以切」是政策，不是「沒事」：數字掉在報告裡，使用者才看得到自己允許了幾處資訊遺失。</summary>
    public List<FitGapSite> AcceptedEllipsis { get; } = [];

    /// <summary>真的判出答案的控制項數（通過或違規都算）。0 就是什麼都沒判，不能說沒問題。</summary>
    public int Decided { get; set; }

    /// <summary>重算成功、而且跟匯出端對得上帳的控制項數。對帳率低就代表這份報告大多靠匯出端自己說。</summary>
    public int CrossChecked { get; set; }

    public IReadOnlyList<string> Themes { get; init; } = [];

    public int CountOf(FitGapReason reason) => Gaps.Count(gap => gap.Reason == reason);

    /// <summary>判出答案的比例。分母是「有判或缺測」的全部控制項 —— 缺測不從分母消失，
    /// 不然報告會變成「量到的都好」而看不出沒量到多少。</summary>
    public double CoveragePercent => Decided + Gaps.Count == 0
        ? 0 : Math.Round(100.0 * Decided / (Decided + Gaps.Count), 1);

    /// <summary>沒有字的控制項（色塊、滑桿、只有圖的）：**不進分母，另外數**。
    /// 只在那份紀錄有量字（至少一個控制項帶 <c>text</c>）時才算 —— 格式 1.9 起每一段都是選填，
    /// 不量字的紀錄缺 <c>text</c> 只代表沒量，照舊是 <see cref="FitGapReason.NoTextSection"/>。</summary>
    public int Textless { get; set; }
}

public static class TextFitAudit
{
    /// <summary>重算與匯出端對帳的預設容差（DIP）。2026-12-09 校準過，紀錄在 <c>docs/校準紀錄.md</c>。
    ///
    /// 三個真的 App（Cornea、QuillNest、Kindling）、41 個畫面、264 筆對帳：238 筆差 0、10 筆差 0.01
    /// （捨入）、**16 筆恰好差 0.02 em**，最大 0.32 DIP。同一個目標跑三次逐位元組相同（0 DIP）。
    ///
    /// ⚠ 那 16 筆全部是「字串裡有一段 emoji」，而且是**每一段一次**（跟那個字本身多寬無關：
    /// 度量表裡 ✓ 的 advance 是 1534 單位、🎉 是 2812，兩個都差 41 單位 = 0.02 × 2048）。所以
    /// 已知的系統誤差是 <c>0.02 × 字級 × emoji 段數</c>，0.5 只蓋得住「字級 × 段數 &lt; 25」——
    /// **兩段 emoji 配 16pt（0.64）或一段配 32pt 就會超出去，誤報 exit 3**。這批樣本剛好每個字串
    /// 最多一段 emoji、字級最多 16pt，所以不要把 0.5 讀成「已經驗證過了」。
    ///
    /// 要修的是 emoji 的進位寬度（原因還沒查到），不是把容差調大 —— 調大會連著放寬另外 248 筆
    /// 現在差值為 0 的字。
    /// </summary>
    public const double DefaultTolerancePx = 0.5;

    /// <summary>
    /// 溢出、被切、比看得到的高度高這三種違規，要超過多少 DIP 才算。**固定的**，等於校準過的預設容差。
    /// </summary>
    /// <remarks>
    /// ⚠ 2026-12-26 攻擊面分析 F302：以前這三處用的就是 <c>--tolerance</c>，而 <c>--tolerance</c> 寫在說明裡的只有
    ///   「重算的寬度跟匯出端的差多少還算對得上」。為了吸收一個吵的匯出端把它調到 20，就連帶讓 20 px 以內的溢出與
    ///   高度超出全部通過、被切的變成沒判的 clipped-elsewhere —— 沒有任何提示。維護者 2026-12-26 定：
    ///   <c>--tolerance</c> 只管對帳，違規照這個固定值判。
    /// ⚠ 不要調大（坑 183）：它是「量尺本身的誤差」，不是「多少溢出可以接受」。
    /// </remarks>
    public const double ViolationMarginPx = DefaultTolerancePx;

    public static MeasuredFitResult Run(IReadOnlyList<ScreenRecording> screens, ScenarioPolicy policy,
        FontResolver fonts, double tolerancePx = DefaultTolerancePx)
    {
        var result = new MeasuredFitResult
        {
            Themes = screens.Select(s => s.Combination.Theme).Distinct().Order(StringComparer.Ordinal).ToList(),
        };

        // 同一個畫面（不分主題）有哪些控制項在某一份紀錄裡帶了 text。別的主題量到字的，這一份缺 text 照舊是缺口。
        var hasText = screens
            .SelectMany(s => s.Controls.Where(c => c.Text is not null).Select(c => (s.Combination with { Theme = "" }, c.Id)))
            .ToHashSet();
        var required = policy.RequiredControls.ToHashSet(StringComparer.Ordinal);

        foreach (var screen in screens)
        {
            var where = screen.Combination.Theme;
            // ⚠ 這份紀錄有量字，才能把「沒有 text」讀成「沒有字」。不量字的產出端缺 text 只代表沒量（2026-12-28，ZeroCel 回報）。
            var measuresText = screen.Controls.Any(c => c.Text is not null);
            var screenKey = screen.Combination with { Theme = "" };
            foreach (var control in screen.Controls)
            {
                if (control.Text is not { } text)
                {
                    // 沒有字的控制項不進分母，另外數。但清單點名要的（必要控制項、或 controls 裡有政策的）
                    // 與別的主題量到字的，照舊是缺口 —— 不然漏交 text 就能把它從分母拿掉（假綠燈那一邊）。
                    if (measuresText && !required.Contains(control.Id) && policy.For(control.Id) is null
                        && !hasText.Contains((screenKey, control.Id)))
                        result.Textless++;
                    else
                        result.Gaps.Add(new FitGapSite(FitGapReason.NoTextSection, where, control.Id));
                    continue;
                }

                var controlPolicy = policy.For(control.Id);
                if (controlPolicy is null)
                {
                    result.Gaps.Add(new FitGapSite(FitGapReason.NoPolicy, where, control.Id));
                    continue;
                }

                var recomputed = Recompute(screen, text, fonts);

                // 對帳。重算得出數字才有帳可對。
                if (recomputed is { } mine)
                {
                    if (Math.Abs(mine - text.RequiredWidth) > tolerancePx)
                    {
                        result.Disagreements.Add(new MeasurementDisagreement(where, control.Id, text.Text,
                            text.RequiredWidth, Math.Round(mine, 2), tolerancePx));
                        // 對不上帳的控制項不判違規也不算判過：我們不知道哪一邊的數字是對的。
                        continue;
                    }
                    result.CrossChecked++;
                }

                // 單行政策（情境清單的 singleLine）。⚠ 2026-12-24 稽核之前這一格必填、讀進來之後**沒有任何地方用**：
                //   單行的控制項換成兩行照樣通過。行數是匯出端排版後**觀測到的**（lineCount）加上字串本身的換行，
                //   兩個都是事實，不靠度量表 —— 所以排在切字的判斷前面：換行才是根因，被切掉常常是換行的結果。
                if (controlPolicy.SingleLine)
                {
                    if (text.IsMultiLine)
                    {
                        result.Decided++;
                        result.Violations.Add(new MeasuredFitViolation(MeasuredFitKind.TextWrapped, where,
                            screen.Combination.Language, control.Id, text.Text,
                            recomputed ?? text.RequiredWidth, text.ActualWidth, true, recomputed is not null)
                        {
                            Lines = Math.Max(text.LineCount, text.SourceLineCount),
                        });
                        continue;
                    }
                    // lineCount 0：匯出端沒排出任何一行，「是不是單行」答不出來（見 UnknownLineCount）
                    if (text.LineCount < 1)
                    {
                        result.Gaps.Add(new FitGapSite(FitGapReason.UnknownLineCount, where, control.Id));
                        continue;
                    }
                }

                // 被切掉是**觀測事實**，不靠任何度量表。所以這一段在對不了帳的時候照樣判。
                if (text.Clipped)
                {
                    // 自己裝得下卻被切 → 切它的是外層，不是它（見 ClippedElsewhere）。
                    if ((recomputed ?? text.RequiredWidth) - text.ActualWidth <= ViolationMarginPx)
                    {
                        result.Gaps.Add(new FitGapSite(FitGapReason.ClippedElsewhere, where, control.Id));
                        continue;
                    }

                    result.Decided++;
                    if (controlPolicy.EllipsisAllowed)
                        result.AcceptedEllipsis.Add(new FitGapSite(FitGapReason.NoPolicy, where, control.Id));
                    else
                        result.Violations.Add(new MeasuredFitViolation(MeasuredFitKind.TextClipped, where,
                            screen.Combination.Language, control.Id, text.Text,
                            recomputed ?? text.RequiredWidth, text.ActualWidth, text.IsMultiLine, recomputed is not null));
                    continue;
                }

                // 多行的字會換行，寬度相減沒有意義，所以寬度那一半這裡沒有話可說。垂直那一半要靠
                // 可用高度 —— 格式 1.5 起有那一格（選填），所以現在分成兩條路。
                //
                // ⚠ 以前這裡不分，一律記 UnverifiedHeight。在那之前更早還是 `result.Decided++`（通過），
                //   而那是一句假話：實測宣告 Height="40" 的 TextBlock 排 8 行，clipped 照樣是 false、
                //   字掉在框外面。「沒被切」不等於「放得下」—— 單行的坑 72 講的是同一件事。
                if (text.IsMultiLine)
                {
                    // 匯出端沒交這一格 → 照舊答不出來。**不要拿 actualHeight 當可用高度** ——
                    // lineCount × 行高 恆等於 actualHeight，拿它自己跟自己比永遠「放得下」。
                    if (text.AvailableHeight is not { } canSee)
                    {
                        result.Gaps.Add(new FitGapSite(FitGapReason.UnverifiedHeight, where, control.Id));
                        continue;
                    }

                    // 兩個都是觀測值（匯出端在真的視窗上量的），所以這裡跟 clipped 同一條規矩：照報。
                    result.Decided++;
                    if (text.ActualHeight - canSee > ViolationMarginPx)
                        result.HeightViolations.Add(new MeasuredHeightViolation(where,
                            screen.Combination.Language, control.Id, text.Text,
                            text.ActualHeight, canSee, text.LineCount, text.Clipped));
                    continue;
                }

                var needs = recomputed ?? text.RequiredWidth;
                if (needs - text.ActualWidth > ViolationMarginPx)
                {
                    // 比框寬而且沒被切 → 溢出去了。匯出端自己說的也照報：報錯頂多一筆誤報，
                    // 不報就是漏報，而漏報錯在「看起來裝得下」那一邊。
                    result.Decided++;
                    result.Violations.Add(new MeasuredFitViolation(MeasuredFitKind.TextOverflows, where,
                        screen.Combination.Language, control.Id, text.Text,
                        needs, text.ActualWidth, false, recomputed is not null));
                    continue;
                }

                if (recomputed is null)
                {
                    // 匯出端說裝得下，我們對不了帳 → **不採信**（見 UnverifiedFit 的說明）。
                    result.Gaps.Add(new FitGapSite(FitGapReason.UnverifiedFit, where, control.Id));
                    continue;
                }

                result.Decided++;
            }
        }

        return result;
    }

    /// <summary>用這個 repo 自己的度量表重算這段字要多寬。量不到就回 null —— <b>絕不回 0</b>。
    ///
    /// ⚠ <see cref="TextMeasure.Measure"/> 在字型鏈是空的時候回寬度 0 而且 <c>IsReliable</c> 是 true
    /// （它的語意是「沒有字要量」）。沒有度量檔、或度量檔裡沒有那支字型時字型鏈就是空的，
    /// 所以這裡要先自己擋掉 —— 不擋的話每一段字都會被算成 0 px、每一個位置都「裝得下」，
    /// 那正是這個 repo 的度量結構說明警告過的謊報健康。
    ///
    /// ⚠ **字串裡寫明的換行（<see cref="RecordedText.Continuation"/>）每一段各量、取最寬的**：那幾段一定分行畫，
    /// 「不換行、不裁切時要多寬」就是最寬那一段（格式 1.4）。0.19 以前只量第一段 —— 第一段不是最寬的時候
    /// 一定對不上帳，整份回 exit 3（ZeroCel 回報 2026-12-28 第 2 點）。
    ///
    /// ⚠ **有 <see cref="RecordedText.ResolvedFontRuns"/> 就照它逐段換字型量**：那是匯出端看到真的拿來畫的家族，
    /// 由別支字型補上的符號（▾ ⏮ 🎵）只看 <c>fontFamily</c> 的話是拿錯字型量，一定對不上帳（同一份回報第 1 點）。
    /// 其中一段的家族度量表裡沒有 → 整段量不到（回 null，照舊不對帳），不是退回 <c>fontFamily</c> 去量。
    /// 各段長度加起來對不上整個字串（含換行字元）時這份原料不能用，退回只看 <c>fontFamily</c> 的舊量法 ——
    /// 那樣量錯會在對帳時說出來，不會被吞掉。段與段的交界不算字距（交界兩邊本來就是不同字型）。</summary>
    private static double? Recompute(ScreenRecording screen, RecordedText text, FontResolver fonts)
    {
        var lines = new List<(int Start, string Text)> { (0, text.Text) };
        var length = text.Text.Length;
        foreach (var line in text.Continuation ?? [])
        {
            length += line.Break == "CRLF" ? 2 : 1;
            lines.Add((length, line.Text));
            length += line.Text.Length;
        }
        if (lines.All(l => l.Text.Length == 0)) return null;

        var runs = text.ResolvedFontRuns;
        var useRuns = runs.Count > 0 && runs.Sum(r => (long)r.Utf16Length) == length;
        var language = screen.Combination.Language;

        FontLookup? Lookup(string family)
        {
            var found = fonts.Resolve(family, text.FontWeight, FontStyleKind.Normal, family, language);
            return found.Chain.Count == 0 || found.Miss != FontMissReason.None ? null : found;
        }

        double widest = 0;
        IReadOnlyList<double>? roundUp = null;
        foreach (var (start, line) in lines)
        {
            if (line.Length == 0) continue;
            double width = 0;
            if (!useRuns)
            {
                if (Lookup(text.FontFamily) is not { } lookup) return null;
                roundUp ??= lookup.RoundUpScales;
                var m = TextMeasure.Measure(line, lookup with { RoundUpScales = null }, text.FontSize, null);
                if (!m.IsReliable) return null;
                width = m.WidthPx;
            }
            else
            {
                var at = 0;
                foreach (var run in runs)
                {
                    var from = Math.Max(at, start);
                    var to = Math.Min(at + run.Utf16Length, start + line.Length);
                    at += run.Utf16Length;
                    if (from >= to) continue;
                    if (Lookup(run.Family) is not { } lookup) return null;
                    roundUp ??= lookup.RoundUpScales;
                    var m = TextMeasure.Measure(line.Substring(from - start, to - from),
                        lookup with { RoundUpScales = null }, text.FontSize, null);
                    if (!m.IsReliable) return null;
                    width += m.WidthPx;
                }
            }
            widest = Math.Max(widest, width);
        }
        // 版面捨入是整行一次（Avalonia 把期望尺寸往上捨入到裝置像素），不是每一段各捨入一次。
        return roundUp is { Count: > 0 } scales ? TextMeasure.RoundUp(widest, scales) : widest;
    }

    public static string KindSlug(MeasuredFitKind kind) => kind switch
    {
        MeasuredFitKind.TextClipped => "text-clipped",
        MeasuredFitKind.TextOverflows => "text-overflows",
        MeasuredFitKind.TextWrapped => "text-wrapped",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string ReasonSlug(FitGapReason reason) => reason switch
    {
        FitGapReason.NoTextSection => "no-text-section",
        FitGapReason.NoPolicy => "no-policy",
        FitGapReason.UnverifiedFit => "unverified-fit",
        FitGapReason.UnverifiedHeight => "unverified-height",
        FitGapReason.ClippedElsewhere => "clipped-elsewhere",
        FitGapReason.UnknownLineCount => "unknown-line-count",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
