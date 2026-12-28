using System.Text.Json;
using System.Text.Json.Nodes;
using XamlFit.Core.Fonts;
using XamlFit.Core.Measured;
using XamlFit.Core.OpenType;

namespace XamlFit.Tests;

/// <summary>
/// 畫面量測入口（<c>xamlfit screen</c>）。
///
/// 這些案例用合成字型（<see cref="SyntheticFont"/>）而且**把真正量到的寬度寫回 requiredWidth**，
/// 所以對帳是由建構保證成立的 —— 不這樣做的話每一案都會先撞上「量測不一致」，測不到後面的判定。
/// 要測對帳自己，就故意把那個數字改錯（<see cref="A_wrong_required_width_is_reported_instead_of_believed"/>）。
/// </summary>
public class MeasuredTextTests
{
    private const string Family = "Test Sans";
    private const double FontSize = 14;

    private static FontResolver Fonts() => new([
        FontMetricsExtractor.FromBytes(SyntheticFont.Build(Family, 400)).Single(),
    ]);

    /// <summary>這支工具自己量這段字會得到幾 px。測試資料的 requiredWidth 就用這個數字。</summary>
    private static double TrueWidth(string text) =>
        TextMeasure.Measure(text, Fonts().Resolve(Family, 400, FontStyleKind.Normal, Family), FontSize, null).WidthPx;

    private static JsonObject Envelope()
    {
        using var input = File.OpenRead(Path.Combine(DataFileTests.RepoRoot()!, "samples", "shared-screens", "pass.json"));
        var sample = JsonNode.Parse(input)!.AsObject();
        return new JsonObject
        {
            ["screenFormatVersion"] = 1,
            ["runId"] = "unit-test",
            ["combination"] = sample["combination"]!.DeepClone(),
            ["fingerprint"] = sample["fingerprint"]!.DeepClone(),
            ["controls"] = new JsonArray(),
        };
    }

    private static JsonObject Text(string text, double? requiredWidth, double actualWidth, bool clipped,
        int lineCount = 1, double actualHeight = 24, JsonArray? continuation = null,
        double? availableHeight = null)
    {
        // 照格式 1.4 填：requiredWidth 是寫明的換行之間最寬的那一段，字型段落蓋住整個字串（含換行字元）。
        var lines = new List<string> { text };
        var length = text.Length;
        foreach (var line in continuation ?? [])
        {
            var next = line!["text"]!.GetValue<string>();
            lines.Add(next);
            length += (line["break"]!.GetValue<string>() == "CRLF" ? 2 : 1) + next.Length;
        }
        var measured = new JsonObject
        {
            ["text"] = text,
            ["fontFamily"] = Family,
            ["fontSize"] = FontSize,
            ["fontWeight"] = 400,
            ["resolvedFontRuns"] = new JsonArray(new JsonObject { ["family"] = Family, ["utf16Length"] = length }),
            ["requiredWidth"] = requiredWidth ?? lines.Max(TrueWidth),
            ["actualWidth"] = actualWidth,
            ["actualHeight"] = actualHeight,
            ["lineCount"] = lineCount,
            ["clipped"] = clipped,
        };
        // 選填欄位：沒給就整格不寫（匯出端說不出來的樣子），不是寫 0。
        if (availableHeight is { } canSee) measured["availableHeight"] = canSee;
        if (continuation is not null) measured["continuation"] = continuation;
        return measured;
    }

    private static MeasuredFitResult Run(JsonObject screen, string policyJson)
    {
        using var screenInput = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(screen));
        using var policyInput = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(policyJson));
        return TextFitAudit.Run([ScreenRecording.Read(screenInput, "unit-test.json")],
            ScenarioPolicy.Read(policyInput), Fonts());
    }

    private const string NoEllipsis = """
        {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":["save"],
         "controls":{"save":{"ellipsisAllowed":false,"singleLine":true}}}
        """;

    // 多行的字要走高度那條路，政策就得允許多行（singleLine:false）。
    // ⚠ 2026-12-24 以前這些案例都用 NoEllipsis（singleLine:true）—— 因為那一格讀進來之後沒有任何地方用；
    //   接上判定之後，單行的控制項換行是另一條規則（TextWrapped），見本檔最後那一段。
    private const string MultiLineAllowed = """
        {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":["save"],
         "controls":{"save":{"ellipsisAllowed":false,"singleLine":false}}}
        """;

    private static JsonObject Screen(JsonObject text, string id = "save")
    {
        var screen = Envelope();
        screen["controls"]!.AsArray().Add(new JsonObject { ["id"] = id, ["text"] = text });
        return screen;
    }

    // ── 開工指令 §2 的驗收表，一列一案 ──────────────────────────────────────

    [Fact]
    public void A_short_string_that_fits_passes()
    {
        var result = Run(Screen(Text("AB", null, actualWidth: 200, clipped: false)), NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Empty(result.Disagreements);
        Assert.Empty(result.Gaps);
        Assert.Equal(1, result.Decided);
        Assert.Equal(1, result.CrossChecked);
    }

    [Fact]
    public void A_clipped_string_is_a_finding_with_the_shortfall()
    {
        var text = "ABABABABAB";
        var result = Run(Screen(Text(text, null, actualWidth: 20, clipped: true)), NoEllipsis);

        var finding = Assert.Single(result.Violations);
        Assert.Equal(MeasuredFitKind.TextClipped, finding.Kind);
        Assert.Equal("save", finding.ControlId);
        Assert.True(finding.WidthVerified, "對帳成功的 finding 要說得出寬度是驗過的");
        Assert.Equal(Math.Round(TrueWidth(text) - 20, 2), finding.OverflowPx);
    }

    [Fact]
    public void Widening_the_same_control_makes_it_pass()
    {
        var text = "ABABABABAB";
        var narrow = Run(Screen(Text(text, null, actualWidth: 20, clipped: true)), NoEllipsis);
        var wide = Run(Screen(Text(text, null, actualWidth: TrueWidth(text) + 10, clipped: false)), NoEllipsis);

        Assert.Equal("save", Assert.Single(narrow.Violations).ControlId);
        Assert.Empty(wide.Violations);
        Assert.Equal(1, wide.Decided);
    }

    [Fact]
    public void A_control_without_a_text_section_is_counted_not_passed()
    {
        var screen = Envelope();
        // 量測段整段不在。⚠ 共用格式 1.9 要求至少有一段量測，所以補一段別的工具的
        // （accessibility），證明「這個控制項有被量，只是沒量文字」。
        screen["controls"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "save",
            ["accessibility"] = new JsonObject { ["state"] = "observed", ["name"] = "Save", ["role"] = "button" },
        });

        var result = Run(screen, NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Equal(0, result.Decided);
        Assert.Equal(1, result.CountOf(FitGapReason.NoTextSection));
        Assert.Equal(0, result.CoveragePercent);
    }

    private static JsonObject Swatch(string id) => new()
    {
        ["id"] = id,
        ["accessibility"] = new JsonObject { ["state"] = "observed", ["name"] = "Red", ["role"] = "button" },
    };

    private static MeasuredFitResult RunAll(IEnumerable<JsonObject> screens, string policyJson)
    {
        using var policyInput = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(policyJson));
        var recordings = screens.Select((screen, i) =>
        {
            using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(screen));
            return ScreenRecording.Read(input, $"unit-test-{i}.json");
        }).ToList();
        return TextFitAudit.Run(recordings, ScenarioPolicy.Read(policyInput), Fonts());
    }

    // 2026-12-28，ZeroCel 接進打包時回報：只有圖的畫面，色塊、滑桿也算進分母。
    [Fact]
    public void A_control_with_no_text_is_left_out_of_coverage_and_counted()
    {
        var screen = Screen(Text("AB", null, actualWidth: 200, clipped: false));
        screen["controls"]!.AsArray().Add(Swatch("swatch"));

        var result = Run(screen, NoEllipsis);

        Assert.Equal(1, result.Decided);
        Assert.Empty(result.Gaps);
        Assert.Equal(1, result.Textless);
        Assert.Equal(100, result.CoveragePercent);
    }

    [Fact]
    public void A_textless_control_the_scenario_list_names_is_still_a_gap()
    {
        var screen = Screen(Text("AB", null, actualWidth: 200, clipped: false));
        screen["controls"]!.AsArray().Add(Swatch("swatch"));
        // 必要控制項、或 controls 裡有政策的：清單說它要被量，缺 text 就是沒量到，不是沒有字。
        const string required = """
            {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":["save","swatch"],
             "controls":{"save":{"ellipsisAllowed":false,"singleLine":true}}}
            """;
        const string declared = """
            {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":["save"],
             "controls":{"save":{"ellipsisAllowed":false,"singleLine":true},"swatch":{"ellipsisAllowed":false,"singleLine":true}}}
            """;

        foreach (var policy in new[] { required, declared })
        {
            var result = Run(screen, policy);
            Assert.Equal(0, result.Textless);
            Assert.Equal(1, result.CountOf(FitGapReason.NoTextSection));
        }
    }

    [Fact]
    public void A_recording_that_measures_no_text_cannot_call_anything_textless()
    {
        // 格式 1.9：每一段都是選填。一份只匯出無障礙的紀錄缺 text 只代表沒量 —— 讀成「沒有字」的話，
        // 任何不量字的產出端都能把控制項從分母拿掉。
        var screen = Envelope();
        screen["controls"]!.AsArray().Add(Swatch("swatch"));
        const string nothingRequired = """
            {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":[],"controls":{}}
            """;

        var result = Run(screen, nothingRequired);

        Assert.Equal(0, result.Textless);
        Assert.Equal(1, result.CountOf(FitGapReason.NoTextSection));
    }

    [Fact]
    public void A_control_whose_text_another_theme_measured_is_still_a_gap()
    {
        var dark = Screen(Text("AB", null, actualWidth: 200, clipped: false));
        dark["controls"]!.AsArray().Add(new JsonObject { ["id"] = "label", ["text"] = Text("AB", null, actualWidth: 200, clipped: false) });
        dark["combination"]!["theme"] = "dark";
        var light = Screen(Text("AB", null, actualWidth: 200, clipped: false));
        light["controls"]!.AsArray().Add(Swatch("label"));
        light["combination"]!["theme"] = "light";

        var result = RunAll([dark, light], NoEllipsis);

        Assert.Equal(0, result.Textless);
        Assert.Equal(1, result.CountOf(FitGapReason.NoTextSection));
    }

    [Fact]
    public void A_wrong_required_width_is_reported_instead_of_believed()
    {
        var text = "ABAB";
        // 匯出端說它只要 1 px。⚠ 不報的話這支工具就只是在做減法，而匯出端算錯沒有人會發現。
        var result = Run(Screen(Text(text, requiredWidth: 1, actualWidth: 200, clipped: false)), NoEllipsis);

        var disagreement = Assert.Single(result.Disagreements);
        Assert.Equal(1, disagreement.ExporterWidth);
        Assert.Equal(Math.Round(TrueWidth(text), 2), disagreement.RecomputedWidth);
        Assert.Equal(0, result.Decided);
        Assert.Empty(result.Violations);
    }

    // ⚠ 這一案以前叫 A_wrapped_string_that_was_not_cut_passes，斷言 `Decided == 1`、`Gaps` 是空的。
    // 2026-12-10 拿真的 WPF 量過之後改掉：那個「通過」是假的。宣告 Height="40" 的 TextBlock 排 8 行，
    // ActualHeight 回報 121.92（整段文字的高度）、glyph 一個都沒少，也就是 clipped=false 而字掉在框外面。
    // 「沒被切」不等於「放得下」——單行的坑 72 講的是同一件事，只是這裡是垂直的。
    // 舊斷言紅掉正是它的用途，所以是改掉它並寫下理由，不是刪掉這一案。
    [Fact]
    public void A_wrapped_string_that_was_not_cut_is_still_not_verified()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        Assert.Empty(result.Violations);
        Assert.Equal(1, result.CountOf(FitGapReason.UnverifiedHeight));
        Assert.Equal(0, result.Decided);
    }

    // 可用高度是唯一缺的東西，而它缺得很徹底：actualHeight 給多大都不會改變答案。
    // 這一案釘住「不要自己算」——lineCount × 行高 == actualHeight 是恆等式（actualHeight 就是
    // 文字自己的高度，不是框的高度），所以拿這兩個相減永遠得到 0，寫了也永遠不會觸發。
    [Theory]
    [InlineData(48)]     // 剛好兩行
    [InlineData(24)]     // 只放得下一行 —— 看起來「應該報」，但資料證明不了
    [InlineData(4800)]   // 大得離譜
    public void The_recorded_height_alone_cannot_decide_a_wrapped_string(double actualHeight)
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: actualHeight,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        Assert.Empty(result.Violations);
        Assert.Equal(1, result.CountOf(FitGapReason.UnverifiedHeight));
    }

    // 落差不擋門（憲法第 2 條）：這一條是新的，所以要自己釘一次。
    [Fact]
    public void An_unverified_height_is_counted_and_never_a_violation()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 3, actualHeight: 72,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        Assert.Empty(result.Violations);
        Assert.Empty(result.Disagreements);
        Assert.Single(result.Gaps);
        Assert.Equal("unverified-height", TextFitAudit.ReasonSlug(result.Gaps[0].Reason));
    }

    [Fact]
    public void A_wrapped_string_whose_last_line_was_cut_is_a_finding()
    {
        var result = Run(Screen(Text("ABA", requiredWidth: 400, actualWidth: 50, clipped: true,
            lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        // requiredWidth 刻意亂寫 → 先撞上對帳。這一案要的是「被切的多行字會報」，所以用一個
        // 對得上帳的寬度重跑一次。
        Assert.Single(result.Disagreements);

        var honest = Run(Screen(Text("ABA", null, actualWidth: 1, clipped: true,
            lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);
        var finding = Assert.Single(honest.Violations);
        Assert.Equal(MeasuredFitKind.TextClipped, finding.Kind);
        Assert.True(finding.MultiLine);
        Assert.Null(finding.OverflowPx);   // 會換行的字，寬度相減沒有意義
    }

    [Fact]
    public void A_control_wide_enough_but_cut_by_something_else_is_pending_not_a_finding()
    {
        var text = "ABAB";
        // 自己裝得下（框比字寬），但匯出端看到它被切了 → 切它的在外層，畫面資料裡沒有外層是誰。
        var result = Run(Screen(Text(text, null, actualWidth: TrueWidth(text) + 50, clipped: true)), NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Equal(1, result.CountOf(FitGapReason.ClippedElsewhere));
        Assert.Equal(0, result.Decided);
    }

    // ── 不變量 ────────────────────────────────────────────────────────────

    [Fact]
    public void The_format_itself_refuses_policy_in_the_screen_data()
    {
        // 開工指令 §2 第 5 點要求「匯出的 JSON 裡出現 ellipsisAllowed、singleLine 就不要當權威」。
        // 共用格式做得更徹底：那兩個屬性的綱要是布林 false，也就是**不准出現** ——
        // 所以帶政策的畫面資料連讀都讀不進來（exit 2），不必靠讀取端自律。
        //
        // ⚠ 這一案同時守著手寫驗證器真的實作了布林 false 綱要。沒實作的關鍵字會被安靜跳過
        //   （見 ScreenSchema 的說明），而「安靜跳過」在這裡的後果就是匯出端可以關掉閘門。
        var screen = Envelope();
        screen["controls"]!.AsArray().Add(new JsonObject
        {
            ["id"] = "save",
            ["text"] = Text("ABABABABAB", null, actualWidth: 20, clipped: true),
            ["ellipsisAllowed"] = true,
            ["singleLine"] = true,
        });

        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(screen));
        var error = Assert.Throws<InvalidDataException>(() => ScreenRecording.Read(input, "unit-test.json"));
        Assert.Equal("invalid controls", error.Message);
    }

    [Fact]
    public void The_scenario_list_can_allow_an_ellipsis_and_the_count_still_shows()
    {
        const string allowed = """
            {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":["save"],
             "controls":{"save":{"ellipsisAllowed":true,"singleLine":true}}}
            """;

        var result = Run(Screen(Text("ABABABABAB", null, actualWidth: 20, clipped: true)), allowed);

        Assert.Empty(result.Violations);
        Assert.Single(result.AcceptedEllipsis);
        Assert.Equal(1, result.Decided);
    }

    [Fact]
    public void A_control_the_scenario_list_never_declares_is_pending_not_passed()
    {
        var result = Run(Screen(Text("AB", null, actualWidth: 200, clipped: false), id: "cancel"), NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Equal(1, result.CountOf(FitGapReason.NoPolicy));
        Assert.Equal(0, result.Decided);
    }

    [Fact]
    public void Text_this_tool_cannot_measure_is_never_counted_as_fitting()
    {
        // 合成字型只有 A、B、中 三個字符，CDEF 它一個都畫不出來 → 這支工具量不到。
        // 匯出端說裝得下，**不採信**。
        // ⚠ TextMeasure.Measure 在字型鏈空的時候回「寬度 0 而且可信」，照用的話每一段字都會
        //   變成 0 px、每個位置都「裝得下」—— 謊報健康。這一案守著那個防線。
        var result = Run(Screen(Text("CDEF", requiredWidth: 60, actualWidth: 200, clipped: false)), NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Empty(result.Disagreements);
        Assert.Equal(1, result.CountOf(FitGapReason.UnverifiedFit));
        Assert.Equal(0, result.Decided);
        Assert.Equal(0, result.CrossChecked);
    }

    [Fact]
    public void Text_this_tool_cannot_measure_is_still_reported_when_the_exporter_saw_it_cut()
    {
        // 同一筆資料、同一個量不到，但匯出端說它被切了 → 照報。
        // 方向刻意不對稱：說「壞了」照報（錯了頂多誤報一筆），說「沒事」不採信（錯了就是漏報）。
        var result = Run(Screen(Text("CDEF", requiredWidth: 300, actualWidth: 20, clipped: true)), NoEllipsis);

        var finding = Assert.Single(result.Violations);
        Assert.Equal(MeasuredFitKind.TextClipped, finding.Kind);
        Assert.False(finding.WidthVerified, "對不了帳的 finding 要說得出寬度沒驗過");
    }

    [Fact]
    public void Text_wider_than_its_box_is_a_finding_even_when_nothing_was_clipped()
    {
        // 坑 72：不換行 + TextTrimming=None 的文字會溢出去疊到隔壁，一個像素都不會被裁，
        // 連執行期的 IsTextTrimmedChanged 都不會觸發。只看 clipped 就會漏掉這一整類。
        var text = "ABABABABAB";
        var result = Run(Screen(Text(text, null, actualWidth: 20, clipped: false)), NoEllipsis);

        var finding = Assert.Single(result.Violations);
        Assert.Equal(MeasuredFitKind.TextOverflows, finding.Kind);
        Assert.Equal(Math.Round(TrueWidth(text) - 20, 2), finding.OverflowPx);
    }
    // ── 共用樣本（XamlAudit samples/screens，格式自己的回歸資料，第 1.7 條）────────────

    /// <summary>
    /// 七個共用樣本在這支工具上的實際判定。
    ///
    /// ⚠ 這七個樣本**沒有一個拿得到 pass**，而且不是這支工具判錯（violation.json 判得出違規，見下面）。
    /// 共用樣本是合成資料（第 1.7 條自己說的），<c>text.requiredWidth</c> 是手寫的整數 146，
    /// 而這支工具**不採信匯出端的數字，自己用字型度量重算一次再對帳**。
    ///
    /// 2026-12-10 拿真的 Segoe UI 度量實量：重算是 <c>143.94</c>，差 2.06 px，遠超預設容差 0.5 ——
    /// 判定 <c>measurement-disagrees</c>，整份 exit 3。沒有度量檔的時候走 <c>unverified-fit</c>，
    /// 0 decided，照樣 exit 3。兩條路都到不了 pass。
    ///
    /// 所以上游（XamlAudit）2026-12-10 把 <c>pass.json</c>、<c>operation-complete.json</c>、
    /// <c>operation-interrupted.json</c> 的 <c>text-fits</c> 三格從 pass 改成 missing-measurement，
    /// 四份副本跟著換。改法有兩種，選的是這一種：另一種是讓那些寬度真的重算得出來（附一份合成字型的
    /// 度量檔，或改用真的量出來的數字），但前者會把一支工具專屬的度量檔塞進共用樣本，
    /// 後者會把樣本綁在某一台機器的字型版本上 —— 寧可那一欄誠實地空著。
    ///
    /// ⚠ <c>violation.json</c> 的 <c>rule-violation</c> **沒有跟著改，不要去「對齊」它**：那一格靠的是
    /// <c>text.clipped: true</c>，是觀測到的事實，不必重算就報得出來（沒有度量檔實測 exit 1）。
    /// 匯出端說「裝不下」可以採信，說「裝得下」要消費端自己確認 —— 憲法第 2 條長在資料上就是這個樣子。
    /// （有度量檔時它會先撞上數字不合而 exit 3；表寫的是沒有度量檔那條路拿得到的答案。）
    ///
    /// 這一案釘的是**實際行為**。上游改了表、或改了樣本，這裡與下面那一案都會紅 —— 那正是要的。
    /// </summary>
    [Theory]
    [InlineData("pass", 0, 0, 1)]
    [InlineData("violation", 1, 1, 0)]
    [InlineData("missing", 0, 0, 1)]
    [InlineData("colours-measured", 0, 0, 4)]
    [InlineData("colours-only", 0, 0, 2)]
    [InlineData("operation-complete", 0, 0, 1)]
    [InlineData("operation-interrupted", 0, 0, 1)]
    public void Every_shared_sample_gets_the_verdict_recorded_here(string sample, int violations, int decided, int gaps)
    {
        var root = DataFileTests.RepoRoot()!;
        var dir = Path.Combine(root, "samples", "shared-screens");
        using var screenInput = File.OpenRead(Path.Combine(dir, sample + ".json"));
        using var policyInput = File.OpenRead(Path.Combine(dir, "expectations.json"));

        // 度量檔刻意是空的：共用樣本的字型（Segoe UI）在 CI 上不一定有，而「有沒有那支字型」
        // 不該改變這個案例的答案。空的度量檔走的是 UnverifiedFit 那條路 —— 正是上面說的落差。
        var result = TextFitAudit.Run([ScreenRecording.Read(screenInput, sample)],
            ScenarioPolicy.Read(policyInput), new FontResolver([]));

        Assert.Equal(violations, result.Violations.Count);
        Assert.Equal(decided, result.Decided);
        Assert.Equal(gaps, result.Gaps.Count);
        Assert.Empty(result.Disagreements);
    }

    [Fact]
    public void The_shared_expectations_say_this_tool_cannot_decide_the_three_synthetic_samples()
    {
        // 上游 2026-12-10 把那三格從 pass 改成 missing-measurement（理由見上面那一案）。
        // 這一案守的是兩個方向：三格被改回 pass 會紅，violation 那一格被「順手對齊」成
        // missing-measurement 也會紅 —— 後者是觀測到的事實，跟前三個不是同一種東西。
        var path = Path.Combine(DataFileTests.RepoRoot()!, "samples", "shared-screens", "expectations.json");
        var samples = JsonNode.Parse(File.ReadAllText(path))!["samples"]!.AsObject();

        foreach (var sample in new[] { "pass.json", "operation-complete.json", "operation-interrupted.json" })
            Assert.Equal("missing-measurement", samples[sample]!["text-fits"]!.GetValue<string>());

        Assert.Equal("rule-violation", samples["violation.json"]!["text-fits"]!.GetValue<string>());
    }

    // 格式 1.5 加了 availableHeight，所以換行的字終於判得出來。
    // 數字是真的量的（XamlA11y 的 fixtures/text 那一格 tootall，Segoe UI 14）：
    // 兩行排出來 37.24 高，而外面那一層只有 20 → 第二行在看得到的範圍外面。
    [Fact]
    public void A_wrapped_string_taller_than_what_can_be_seen_is_a_violation()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: 37.24, availableHeight: 20,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        Assert.Equal(1, result.Decided);
        Assert.Equal(0, result.CountOf(FitGapReason.UnverifiedHeight));
        Assert.Empty(result.Violations);   // 寬度那一半照舊沒有話可說
        var v = Assert.Single(result.HeightViolations);
        Assert.Equal(37.24, v.TextHeightPx);
        Assert.Equal(20, v.AvailableHeightPx);
        Assert.Equal(17.24, v.BeyondPx);
        Assert.Equal(2, v.LineCount);
        Assert.False(v.Clipped);           // ⚠ 沒被切，卻放不下 —— 這一條就是這個欄位的理由
    }

    // 對照組（同一批固定案例的 wrapped）：兩行、沒有東西限制它，所以看得到的高度就是文字的高度。
    [Fact]
    public void A_wrapped_string_that_fits_the_visible_height_passes()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: 37.24, availableHeight: 37.24,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        Assert.Equal(1, result.Decided);
        Assert.Empty(result.HeightViolations);
        Assert.Equal(0, result.CountOf(FitGapReason.UnverifiedHeight));
    }

    // ⚠ 這一條釘住「不要拿 actualHeight 當可用高度」那個偷懶的寫法。
    // 量過的九個固定案例裡有八個兩者相等，所以光靠它們，那種實作全綠（實際變異過）。
    // 這裡同時釘住兩邊：相等 → 放得下，而且是**判出來的**（不是 unverified）。
    [Theory]
    [InlineData(24)]
    [InlineData(37.24)]
    [InlineData(121.92)]
    public void The_visible_height_equal_to_the_text_height_always_fits(double both)
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: both, availableHeight: both,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        Assert.Empty(result.HeightViolations);
        Assert.Equal(1, result.Decided);
    }

    // 容差那一邊：差一點點不報（同寬度那一半）。
    [Fact]
    public void A_hair_over_the_visible_height_is_within_tolerance()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: 37.3, availableHeight: 37.24,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed);

        Assert.Empty(result.HeightViolations);
        Assert.Equal(1, result.Decided);
    }

    // ── --tolerance 只管對帳（2026-12-26 攻擊面分析 F302） ──────────────────────
    // 以前同一個數字也是違規的門檻：為了吸收一個吵的匯出端調成 20，20 px 以內的溢出、高度超出全部通過，
    // 被切的變成沒判的 clipped-elsewhere。維護者定的：違規照固定的 ViolationMarginPx 判。

    private static MeasuredFitResult RunWithTolerance(JsonObject screen, string policyJson, double tolerancePx)
    {
        using var screenInput = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(screen));
        using var policyInput = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(policyJson));
        return TextFitAudit.Run([ScreenRecording.Read(screenInput, "unit-test.json")],
            ScenarioPolicy.Read(policyInput), Fonts(), tolerancePx);
    }

    [Fact]
    public void A_large_tolerance_does_not_let_an_overflow_through()
    {
        var text = "ABABABABAB";
        var result = RunWithTolerance(Screen(Text(text, null, actualWidth: TrueWidth(text) - 15, clipped: false)), NoEllipsis, 20);

        var finding = Assert.Single(result.Violations);
        Assert.Equal(MeasuredFitKind.TextOverflows, finding.Kind);
        Assert.Equal(1, result.Decided);
    }

    [Fact]
    public void A_large_tolerance_does_not_turn_a_clipping_into_clipped_elsewhere()
    {
        var text = "ABABABABAB";
        var result = RunWithTolerance(Screen(Text(text, null, actualWidth: TrueWidth(text) - 15, clipped: true)), NoEllipsis, 20);

        Assert.Equal(MeasuredFitKind.TextClipped, Assert.Single(result.Violations).Kind);
        Assert.Equal(0, result.CountOf(FitGapReason.ClippedElsewhere));
    }

    [Fact]
    public void A_large_tolerance_does_not_let_a_height_overflow_through()
    {
        var result = RunWithTolerance(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: 37.24, availableHeight: 25,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), MultiLineAllowed, 20);

        Assert.Single(result.HeightViolations);
    }

    // 另一半：--tolerance 照舊決定對帳。差 3 px 的 requiredWidth，預設 0.5 是不一致（exit 3），5 就對得上。
    [Fact]
    public void The_tolerance_still_decides_whether_the_two_widths_agree()
    {
        var text = "ABAB";
        var screen = Screen(Text(text, requiredWidth: TrueWidth(text) + 3, actualWidth: 200, clipped: false));

        Assert.Single(RunWithTolerance(screen, NoEllipsis, TextFitAudit.DefaultTolerancePx).Disagreements);
        var loose = RunWithTolerance(screen, NoEllipsis, 5);
        Assert.Empty(loose.Disagreements);
        Assert.Equal(1, loose.CrossChecked);
        Assert.Equal(1, loose.Decided);
    }

    [Fact]
    public void The_violation_margin_is_the_calibrated_default()
    {
        // 坑 183：0.5 是量尺本身的誤差，不是可以接受的溢出。改這個數字要另外校準，不能順手放寬
        Assert.Equal(TextFitAudit.DefaultTolerancePx, TextFitAudit.ViolationMarginPx);
        Assert.Equal(0.5, TextFitAudit.ViolationMarginPx);
    }

    // 單行的字不走高度這條路：它的答案在寬度那一半（坑 72）。
    // 少這一條的話，「每一筆都判高度」會讓單行被切的那些多報一筆。
    [Fact]
    public void A_single_line_string_is_still_judged_on_width_only()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 1, actualHeight: 100, availableHeight: 20)), NoEllipsis);

        Assert.Empty(result.HeightViolations);
        Assert.Equal(1, result.Decided);
    }

    // ── 重算的原料：寫明的換行與字型段落（ZeroCel 回報 2026-12-28 第 1、2 點）──────────────

    private static JsonArray Runs(params (string Family, int Length)[] runs) =>
        new([.. runs.Select(r => (JsonNode)new JsonObject { ["family"] = r.Family, ["utf16Length"] = r.Length })]);

    // 0.19 只量第一段：「A」對「ABAB」一定對不上帳 → exit 3。
    [Fact]
    public void A_later_written_line_wider_than_the_first_still_reconciles()
    {
        var text = Text("A", null, actualWidth: 200, clipped: false, lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "CRLF", ["text"] = "ABAB" }), availableHeight: 100);
        Assert.Equal(TrueWidth("ABAB"), text["requiredWidth"]!.GetValue<double>());

        var result = Run(Screen(text), MultiLineAllowed);

        Assert.Empty(result.Disagreements);
        Assert.Equal(1, result.CrossChecked);
    }

    // fontFamily 寫的字型度量表裡沒有，但畫它的那支有 → 照段落量得到、對得上帳。
    // 0.19 只看 fontFamily：量不到、不對帳（CrossChecked 0）。
    [Fact]
    public void The_resolved_runs_choose_the_font_not_the_declared_family()
    {
        var text = Text("ABAB", null, actualWidth: 200, clipped: false);
        text["fontFamily"] = "Nowhere Sans";
        text["resolvedFontRuns"] = Runs((Family, 2), (Family, 2));

        var result = Run(Screen(text), NoEllipsis);

        Assert.Empty(result.Disagreements);
        Assert.Equal(1, result.CrossChecked);
    }

    // 由別支字型補的符號：那支度量表裡沒有 → 量不到、不對帳，不是拿 fontFamily 量出一個對不上的數字。
    // 0.19 用 Test Sans 量整段 → 對不上帳 → exit 3。
    [Fact]
    public void A_run_drawn_by_a_font_without_metrics_is_not_reconciled()
    {
        var text = Text("ABAB", requiredWidth: 999, actualWidth: 2000, clipped: false);
        text["resolvedFontRuns"] = Runs((Family, 2), ("Segoe UI Emoji", 2));

        var result = Run(Screen(text), NoEllipsis);

        Assert.Empty(result.Disagreements);
        Assert.Equal(0, result.CrossChecked);
    }

    // 段落加起來不是整個字串：這份原料不能用，退回 fontFamily 的量法 —— 算錯的匯出端照樣被抓到。
    [Fact]
    public void Runs_that_do_not_cover_the_string_fall_back_to_the_declared_family()
    {
        var text = Text("ABAB", requiredWidth: 1, actualWidth: 200, clipped: false);
        text["resolvedFontRuns"] = Runs((Family, 1));

        var result = Run(Screen(text), NoEllipsis);

        var disagreement = Assert.Single(result.Disagreements);
        Assert.Equal(Math.Round(TrueWidth("ABAB"), 2), disagreement.RecomputedWidth);
    }

    // ── 邊界：什麼都沒交、中文與表情符號 ─────────────────────────────────────────

    [Fact]
    public void No_recordings_at_all_decide_nothing()
    {
        // 0 份紀錄 → 0 判定，而且涵蓋率是 0 不是 100（「0 個裡全部都看過」不能讀成滿分）。
        // ⚠ 這條守的是 CoveragePercent；空輸入下 Decided 本來就是 0。
        //   screen 把 Decided == 0 當成 exit 3 那條（ScreenCommand.Decide）由 verify-cli.sh 的
        //   「screen, nothing decided is not a pass」（missing.json）實跑守住 —— 測試專案不參考 CLI。
        using var policyInput = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(NoEllipsis));
        var result = TextFitAudit.Run([], ScenarioPolicy.Read(policyInput), Fonts());

        Assert.Equal(0, result.Decided);
        Assert.Equal(0, result.CoveragePercent);
        Assert.Empty(result.Violations);
        Assert.Empty(result.Themes);
    }

    [Fact]
    public void A_recording_with_no_controls_decides_nothing()
    {
        var result = Run(Envelope(), NoEllipsis);

        Assert.Equal(0, result.Decided);
        Assert.Empty(result.Gaps);
        Assert.Equal(0, result.CoveragePercent);
    }

    [Fact]
    public void Chinese_text_the_font_draws_is_cross_checked_and_judged()
    {
        // 合成字型有「中」（1000／1000 em）：中日韓文字跟拉丁字母走同一條重算與對帳的路
        var text = "中AB中";
        var fits = Run(Screen(Text(text, null, actualWidth: TrueWidth(text) + 10, clipped: false)), NoEllipsis);
        var overflows = Run(Screen(Text(text, null, actualWidth: 20, clipped: false)), NoEllipsis);

        Assert.Equal(1, fits.CrossChecked);
        Assert.Equal(1, fits.Decided);
        Assert.Empty(fits.Violations);
        var finding = Assert.Single(overflows.Violations);
        Assert.True(finding.WidthVerified);
        Assert.Equal(Math.Round(TrueWidth(text) - 20, 2), finding.OverflowPx);
    }

    [Theory]
    [InlineData("儲存")]          // 字型裡沒有的中文字
    [InlineData("AB🚀")]          // 代理對（surrogate pair）：字型沒有這個字
    [InlineData("中✓")]           // 混了一個字型沒有的符號
    public void Chinese_or_emoji_text_the_font_cannot_draw_is_never_counted_as_fitting(string text)
    {
        // 匯出端說裝得下、這支工具量不到 → unverified-fit，不是通過。
        // 少了一個字就把整段量成「比較窄」，錯的方向正是「看起來裝得下」。
        var result = Run(Screen(Text(text, requiredWidth: 30, actualWidth: 500, clipped: false)), NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Empty(result.Disagreements);
        Assert.Equal(1, result.CountOf(FitGapReason.UnverifiedFit));
        Assert.Equal(0, result.Decided);
    }

    [Fact]
    public void A_finding_keeps_its_chinese_and_emoji_text_as_recorded()
    {
        // 報告印的是使用者自己的介面文字：不能在路上被截斷成半個代理對，或被正規化掉。
        // ⚠ 尾巴的 e + U+0301（組合用的重音符）是為了讓正規化看得出來：NFC 會把它併成一個 é，
        //   NFKC 也會。只有「中🚀AB」的話，做了正規化字串也一模一樣，這條擋不到。
        var text = "中🚀ABe\u0301";
        var result = Run(Screen(Text(text, requiredWidth: 300, actualWidth: 20, clipped: true)), NoEllipsis);

        var finding = Assert.Single(result.Violations);
        Assert.Equal(text, finding.Text);
        Assert.Equal(text.Length, finding.Text.Length);
        Assert.False(finding.WidthVerified, "🚀 量不到，寬度是匯出端說的、沒有驗過");
    }

    // ── singleLine（2026-12-24 稽核：一定要寫、讀進來卻沒有任何地方用） ─────────────────

    [Fact]
    public void A_single_line_control_laid_out_on_two_lines_is_a_violation()
    {
        // 匯出端排版後看到兩行（字串本身沒有換行）：以前照樣通過
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false, lineCount: 2, actualHeight: 48)), NoEllipsis);

        var v = Assert.Single(result.Violations);
        Assert.Equal(MeasuredFitKind.TextWrapped, v.Kind);
        Assert.Equal("text-wrapped", TextFitAudit.KindSlug(v.Kind));
        Assert.Equal(2, v.Lines);
        Assert.Null(v.OverflowPx);
        Assert.Equal(1, result.Decided);
    }

    [Fact]
    public void A_single_line_control_whose_text_has_a_line_break_is_a_violation()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false, lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), NoEllipsis);

        Assert.Equal(MeasuredFitKind.TextWrapped, Assert.Single(result.Violations).Kind);
    }

    [Fact]
    public void A_wrap_is_not_excused_by_an_allowed_ellipsis()
    {
        // 換行之後最後一行被切：可以切不等於可以換行 —— 換行才是根因
        const string ellipsisButSingle = """
            {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":["save"],
             "controls":{"save":{"ellipsisAllowed":true,"singleLine":true}}}
            """;
        var result = Run(Screen(Text("ABA", null, actualWidth: 1, clipped: true, lineCount: 2, actualHeight: 48)), ellipsisButSingle);

        Assert.Equal(MeasuredFitKind.TextWrapped, Assert.Single(result.Violations).Kind);
        Assert.Empty(result.AcceptedEllipsis);
    }

    [Fact]
    public void A_control_that_may_wrap_is_not_judged_on_its_line_count()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false, lineCount: 2, actualHeight: 48)), MultiLineAllowed);

        Assert.Empty(result.Violations);
        Assert.Equal(1, result.CountOf(FitGapReason.UnverifiedHeight));
    }

    [Fact]
    public void A_single_line_control_with_no_laid_out_line_is_unknown_not_single()
    {
        // lineCount 0：匯出端沒排出任何一行。猜成 1 行就是把「沒畫出來」當成「確實是單行」而通過
        var result = Run(Screen(Text("AB", null, actualWidth: 200, clipped: false, lineCount: 0)), NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Equal(1, result.CountOf(FitGapReason.UnknownLineCount));
        Assert.Equal("unknown-line-count", TextFitAudit.ReasonSlug(FitGapReason.UnknownLineCount));
        Assert.Equal(0, result.Decided);

        // 不要求單行的控制項，行數答不出來也不影響寬度那一半
        var free = Run(Screen(Text("AB", null, actualWidth: 200, clipped: false, lineCount: 0)), MultiLineAllowed);
        Assert.Equal(1, free.Decided);
        Assert.Equal(0, free.CountOf(FitGapReason.UnknownLineCount));
    }

    /// <summary>
    /// 格式的 <c>integer</c> 收 <c>1.0</c> 與 <c>7e2</c>（JSON 的整數值不限寫法），綱要也照收。
    /// 之前 <c>fontWeight</c>、<c>lineCount</c>、<c>utf16Length</c> 都用 <c>GetInt32</c> 讀，那種寫法丟
    /// <see cref="FormatException"/>，不在讀檔的 catch 裡 —— 整支程式當掉，不是 exit 2。
    /// </summary>
    [Theory]
    [InlineData("fontWeight", "4e2", 400)]
    [InlineData("fontWeight", "400.0", 400)]
    [InlineData("lineCount", "1.0", 1)]
    [InlineData("utf16Length", "2.0", 2)]
    public void A_whole_number_is_read_however_it_is_written(string field, string written, int expected)
    {
        var text = Text("AB", null, actualWidth: 200, clipped: false);
        if (field == "utf16Length") text["resolvedFontRuns"]![0]!["utf16Length"] = JsonNode.Parse(written);
        else text[field] = JsonNode.Parse(written);
        var read = ReadOne(Screen(text));
        var actual = field switch
        {
            "fontWeight" => read.FontWeight,
            "lineCount" => read.LineCount,
            _ => read.ResolvedFontRuns[0].Utf16Length,
        };
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// 只給了下限的欄位（<c>lineCount</c>、<c>utf16Length</c>）寫一個超出 <see cref="int"/> 的整數，綱要照收。
    /// 那是輸入錯誤（exit 2），不是截斷成別的數、也不是 <see cref="OverflowException"/> 讓程式當掉。
    /// </summary>
    [Theory]
    [InlineData("lineCount")]
    [InlineData("utf16Length")]
    public void A_whole_number_too_large_to_hold_is_an_input_error(string field)
    {
        var text = Text("AB", null, actualWidth: 200, clipped: false);
        if (field == "utf16Length") text["resolvedFontRuns"]![0]!["utf16Length"] = JsonNode.Parse("1e12");
        else text[field] = JsonNode.Parse("1e12");
        var error = Assert.Throws<InvalidDataException>(() => ReadOne(Screen(text)));
        Assert.Equal($"invalid {field}", error.Message);
    }

    private static RecordedText ReadOne(JsonObject screen)
    {
        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(screen));
        return Assert.Single(ScreenRecording.Read(input, "unit-test.json").Controls).Text!;
    }
}
