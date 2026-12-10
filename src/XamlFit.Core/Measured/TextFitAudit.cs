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
    /// 這段字會換行，而「最後一行看不看得見」需要**可用高度** —— 共用格式沒有那個欄位。
    ///
    /// ⚠ 這一條取代的是一句假話。以前換行又沒被切就 <c>Decided++</c>（通過），而 2026-12-10 拿真的
    /// WPF 量過：宣告 <c>Height="40"</c> 的 TextBlock，8 行字排出來 <c>ActualHeight</c> 還是 121.92
    /// （整段文字的高度），<c>DesiredSize</c> 才是 40，而且 glyph 一個都沒少 —— 也就是
    /// <b><c>clipped</c> 是 false、字卻掉在框外面</b>（外層要是會裁就整段看不見）。所以「沒被切」
    /// 完全不代表放得下，跟單行的坑 72 是同一回事。
    ///
    /// ⚠ 為什麼不改成自己算：<c>lineCount × 行高 == actualHeight</c> 是**恆等式**（實測每一案都相等，
    /// 因為 <c>actualHeight</c> 就是文字自己的高度，不是框的高度），拿這兩個相減永遠得到 0。
    /// 要判這件事得先有「祖先交集的可見高度」—— 寬度那一側有（<c>actualWidth</c> 就是），垂直沒有。
    /// 那是上游（XamlAudit 的共用格式加兩支產出端）的工作，不是這裡繞得過去的。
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
}

/// <summary>一筆違規。<b>沒有 File／Line</b>：實測資料沒有原始碼位置，拿 <c>""</c>／<c>0</c> 填就是說謊
/// （消費端分不出「這筆沒有來源位置」跟「這筆在第 0 行」）。定位是情境、控制項與語言。</summary>
public sealed record MeasuredFitViolation(MeasuredFitKind Kind, string Screen, string Language, string ControlId,
    string Text, double NeedsPx, double ActualWidth, bool MultiLine, bool WidthVerified)
{
    /// <summary>溢出多少 DIP。多行的字沒有這個數字（它會換行，寬度相減沒有意義）。</summary>
    public double? OverflowPx => MultiLine ? null : Math.Round(NeedsPx - ActualWidth, 2);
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

    public static MeasuredFitResult Run(IReadOnlyList<ScreenRecording> screens, ScenarioPolicy policy,
        FontResolver fonts, double tolerancePx = DefaultTolerancePx)
    {
        var result = new MeasuredFitResult
        {
            Themes = screens.Select(s => s.Combination.Theme).Distinct().Order(StringComparer.Ordinal).ToList(),
        };

        foreach (var screen in screens)
        {
            var where = screen.Combination.Theme;
            foreach (var control in screen.Controls)
            {
                if (control.Text is not { } text)
                {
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

                // 被切掉是**觀測事實**，不靠任何度量表。所以這一段在對不了帳的時候照樣判。
                if (text.Clipped)
                {
                    // 自己裝得下卻被切 → 切它的是外層，不是它（見 ClippedElsewhere）。
                    if ((recomputed ?? text.RequiredWidth) - text.ActualWidth <= tolerancePx)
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

                // 多行的字會換行，寬度相減沒有意義，所以寬度那一半這裡沒有話可說；而垂直那一半
                // 需要可用高度，共用格式沒有那個欄位。兩半都答不出來 → 這個控制項就是沒判出來。
                //
                // ⚠ 以前這裡是 `result.Decided++`（通過）。那是一句假話：實測宣告 Height="40" 的
                //   TextBlock 排 8 行，clipped 照樣是 false、字掉在框外面（見 UnverifiedHeight）。
                //   「沒被切」不等於「放得下」—— 單行的坑 72 講的是同一件事。
                if (text.IsMultiLine)
                {
                    result.Gaps.Add(new FitGapSite(FitGapReason.UnverifiedHeight, where, control.Id));
                    continue;
                }

                var needs = recomputed ?? text.RequiredWidth;
                if (needs - text.ActualWidth > tolerancePx)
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
    /// 那正是這個 repo 的度量結構說明警告過的謊報健康。</summary>
    private static double? Recompute(ScreenRecording screen, RecordedText text, FontResolver fonts)
    {
        if (text.Text.Length == 0) return null;

        var lookup = fonts.Resolve(text.FontFamily, text.FontWeight, FontStyleKind.Normal, text.FontFamily,
            screen.Combination.Language);
        if (lookup.Chain.Count == 0 || lookup.Miss != FontMissReason.None) return null;

        var measurement = TextMeasure.Measure(text.Text, lookup, text.FontSize, null);
        return measurement.IsReliable ? measurement.WidthPx : null;
    }

    public static string KindSlug(MeasuredFitKind kind) => kind switch
    {
        MeasuredFitKind.TextClipped => "text-clipped",
        MeasuredFitKind.TextOverflows => "text-overflows",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string ReasonSlug(FitGapReason reason) => reason switch
    {
        FitGapReason.NoTextSection => "no-text-section",
        FitGapReason.NoPolicy => "no-policy",
        FitGapReason.UnverifiedFit => "unverified-fit",
        FitGapReason.UnverifiedHeight => "unverified-height",
        FitGapReason.ClippedElsewhere => "clipped-elsewhere",
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
