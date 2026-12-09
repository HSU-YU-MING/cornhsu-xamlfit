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
        int lineCount = 1, double actualHeight = 24, JsonArray? continuation = null)
    {
        var measured = new JsonObject
        {
            ["text"] = text,
            ["fontFamily"] = Family,
            ["fontSize"] = FontSize,
            ["fontWeight"] = 400,
            ["resolvedFontRuns"] = new JsonArray(new JsonObject { ["family"] = Family, ["utf16Length"] = text.Length }),
            ["requiredWidth"] = requiredWidth ?? TrueWidth(text),
            ["actualWidth"] = actualWidth,
            ["actualHeight"] = actualHeight,
            ["lineCount"] = lineCount,
            ["clipped"] = clipped,
        };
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
        {"scenario":"preferences","requiredControls":["save"],
         "controls":{"save":{"ellipsisAllowed":false,"singleLine":true}}}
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

    [Fact]
    public void A_wrapped_string_that_was_not_cut_passes()
    {
        var result = Run(Screen(Text("ABA", null, actualWidth: 200, clipped: false,
            lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), NoEllipsis);

        Assert.Empty(result.Violations);
        Assert.Empty(result.Gaps);
        Assert.Equal(1, result.Decided);
    }

    [Fact]
    public void A_wrapped_string_whose_last_line_was_cut_is_a_finding()
    {
        var result = Run(Screen(Text("ABA", requiredWidth: 400, actualWidth: 50, clipped: true,
            lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), NoEllipsis);

        // requiredWidth 刻意亂寫 → 先撞上對帳。這一案要的是「被切的多行字會報」，所以用一個
        // 對得上帳的寬度重跑一次。
        Assert.Single(result.Disagreements);

        var honest = Run(Screen(Text("ABA", null, actualWidth: 1, clipped: true,
            lineCount: 2, actualHeight: 48,
            continuation: new JsonArray(new JsonObject { ["break"] = "LF", ["text"] = "BAB" }))), NoEllipsis);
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
            {"scenario":"preferences","requiredControls":["save"],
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
    /// ⚠ 三個樣本跟 XamlAudit 的 <c>expectations.json</c> 不一樣，而且**不是這支工具判錯**：
    /// <c>pass.json</c>、<c>operation-complete.json</c>、<c>operation-interrupted.json</c> 的
    /// <c>text-fits</c> 欄寫著 <c>pass</c>，實際是「不可信」。
    ///
    /// 原因是結構性的：這些樣本是**合成資料**（第 1.7 條自己說的），裡面的 <c>requiredWidth</c>
    /// 是編出來的數字。而四支消費者裡只有這一支會**自己重算一次**再跟匯出端對帳 —— 編出來的寬度
    /// 無論用哪一份度量檔都重算不出來，所以這支工具只能說「匯出端說裝得下，我對不了帳，不採信」。
    ///
    /// 換成真資料就不會這樣（真的產出端量的是真字型的真寬度）。要讓共用樣本也能走完這支的判定，
    /// 上游得二選一：
    /// <list type="number">
    /// <item>樣本附一份合成度量檔，讓那些寬度真的重算得出來；或</item>
    /// <item>把這三個樣本的 <c>text-fits</c> 改成 <c>missing-measurement</c> —— 那才是誠實的預期，
    ///   而且跟表裡 <c>text-contrast</c> 在同一個樣本上已經寫 <c>missing-measurement</c> 是同一條道理。</item>
    /// </list>
    ///
    /// 在上游決定之前，這個案例釘的是**實際行為**，不是預期表。所以上游改了表、或改了樣本，
    /// 這裡都會紅 —— 那正是要的：落差不可以靜靜地存在。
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
    public void The_shared_expectations_still_say_pass_for_the_three_samples_this_tool_cannot_confirm()
    {
        // 上游一旦改了那三欄（兩種改法都可以，見上面那一案的說明），這裡就會紅，
        // 提醒把上面的 InlineData 與這一案一起更新。沒有這一案，落差會變成「大家都忘了」。
        var path = Path.Combine(DataFileTests.RepoRoot()!, "samples", "shared-screens", "expectations.json");
        var samples = JsonNode.Parse(File.ReadAllText(path))!["samples"]!.AsObject();

        foreach (var sample in new[] { "pass.json", "operation-complete.json", "operation-interrupted.json" })
            Assert.Equal("pass", samples[sample]!["text-fits"]!.GetValue<string>());
    }
}
