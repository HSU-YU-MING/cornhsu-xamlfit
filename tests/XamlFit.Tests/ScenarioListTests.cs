using System.Text;
using System.Text.Json;
using XamlFit.Core.Measured;

namespace XamlFit.Tests;

/// <summary>
/// 情境清單（<c>--expectations</c>）本身讀得對不對。
///
/// 它是政策的唯一來源（見 <see cref="ScenarioPolicy"/>）：改它要過 PR，而它的形狀一旦被放寬，
/// 一份寫錯的清單就會讓閘門變成「什麼都沒宣告 → 全部 no-policy」或更糟的「宣告了但對不上任何控制項」——
/// 兩種都不會有任何紅燈。<see cref="MeasuredTextTests"/> 只把清單當輸入餵進去，從來沒有問過
/// 壞掉的清單會怎樣，所以讀取那一層的每一道拒絕都在這裡各釘一案。
///
/// ⚠ 2026-12-24 稽核之後照上游 scenario.schema.json 讀（四支同一套）：<c>scenarioFormatVersion</c> 必填、只收 1；
///   controlPolicy 的每一欄都可以省略、省略就取最嚴的值（以前兩欄都要寫，只寫別支工具欄位的控制項整份 exit 2）；
///   <c>requiredRules.XamlFit</c> 讀進來，列了這個版本沒有的規則由 CLI 擋成 exit 2。
/// </summary>
public class ScenarioListTests
{
    private static ScenarioPolicy Read(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return ScenarioPolicy.Read(input);
    }

    private const string Strict = "\"ellipsisAllowed\":false,\"singleLine\":false";

    [Fact]
    public void A_minimal_list_reads_and_a_declared_control_gets_its_policy()
    {
        var policy = Read("""
            {"scenarioFormatVersion":1,"scenario":"preferences","requiredControls":["save"],
             "controls":{"save":{"ellipsisAllowed":true,"singleLine":false}}}
            """);

        Assert.Equal("preferences", policy.Scenario);
        Assert.Equal(["save"], policy.RequiredControls);
        Assert.Equal(new ControlPolicy(EllipsisAllowed: true, SingleLine: false), policy.For("save"));
    }

    [Fact]
    public void A_control_the_list_does_not_declare_has_no_policy_not_a_default()
    {
        // null，不是一個預設值：「沒人說」要走到 no-policy（計數、不算通過），
        // 給任何預設值都等於替使用者決定了哪裡可以切。
        var policy = Read("{\"scenarioFormatVersion\":1,\"scenario\":\"s\",\"requiredControls\":[],\"controls\":{\"save\":{" + Strict + "}}}");

        Assert.Null(policy.For("cancel"));
        Assert.Null(policy.For("Save"));   // id 比對分大小寫：x:Name 本來就分
    }

    [Fact]
    public void A_list_with_no_controls_section_reads_and_declares_nothing()
    {
        var policy = Read("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[]}""");

        Assert.Empty(policy.Controls);
        Assert.Null(policy.For("save"));
    }

    [Theory]
    [InlineData("[]")]                                                          // 根不是物件
    [InlineData("""{"scenarioFormatVersion":1,"requiredControls":[]}""")]                                  // 沒有 scenario
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"","requiredControls":[]}""")]                    // scenario 是空字串
    [InlineData("""{"scenarioFormatVersion":1,"scenario":7,"requiredControls":[]}""")]                     // scenario 不是字串
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s"}""")]                                         // 沒有 requiredControls
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":"save"}""")]               // requiredControls 不是陣列
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[7]}""")]                  // 項目不是字串
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[""]}""")]                 // 空的 id
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[".save"]}""")]            // 開頭不能是標點
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":["儲存"]}""")]              // id 只收 ASCII（x:Name 的寫法）
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":["save🚀"]}""")]           // 表情符號
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":["save button"]}""")]      // 空白
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],"controls":[]}""")]     // controls 不是物件
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],"controls":{"save":true}}""")]   // 政策不是物件
    [InlineData("""{"scenario":"s","requiredControls":[]}""")]                   // 沒有 scenarioFormatVersion（上游必填）
    [InlineData("""{"scenarioFormatVersion":2,"scenario":"s","requiredControls":[]}""")]   // 這個版本讀不懂的版本
    [InlineData("""{"scenarioFormatVersion":"1","scenario":"s","requiredControls":[]}""")] // 字串不是數字
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],"controls":{"save":{"ellipsisAllowed":"true"}}}""")]   // 寫了就要是布林
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],"requiredRules":[]}""")]          // requiredRules 不是物件
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],"requiredRules":{"XamlFit":[]}}""")]          // 自己那一欄是空的
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],"requiredRules":{"XamlFit":"text-fits"}}""")] // 不是陣列
    [InlineData("""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],"requiredRules":{"XamlFit":[7]}}""")]         // 項目不是字串
    public void A_list_that_does_not_have_the_shape_is_refused(string json)
    {
        // 讀不懂的清單是輸入錯誤（screen 回 exit 2），不是「沒宣告」：
        // 後者會把每一個控制項都變成 no-policy，而那看起來只是「這次判得比較少」。
        Assert.Throws<InvalidDataException>(() => Read(json));
    }

    [Fact]
    public void A_control_id_of_the_longest_allowed_length_reads_and_one_more_is_refused()
    {
        // 共用格式的 nodeId：第一個字元加最多 79 個 → 80 個字元
        var longest = new string('a', 80);
        Assert.Equal([longest], Read($$"""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":["{{longest}}"]}""").RequiredControls);

        var tooLong = new string('a', 81);
        Assert.Throws<InvalidDataException>(() => Read($$"""{"scenarioFormatVersion":1,"scenario":"s","requiredControls":["{{tooLong}}"]}"""));
    }

    [Theory]
    [InlineData("儲存")]
    [InlineData("save🚀")]
    [InlineData("")]
    [InlineData("-save")]
    public void A_policy_keyed_by_an_id_no_recording_can_carry_is_refused(string key)
    {
        // 鍵跟畫面資料的 controls[].id 不是同一套寫法的話，這條政策永遠配不上任何控制項，
        // 而且沒有人會發現 —— 宣告了「不准切」，結果那個控制項照樣走 no-policy。
        var json = JsonSerializer.Serialize(key);
        Assert.Throws<InvalidDataException>(() =>
            Read("{\"scenarioFormatVersion\":1,\"scenario\":\"s\",\"requiredControls\":[],\"controls\":{" + json + ":{" + Strict + "}}}"));
    }

    [Theory]
    [InlineData("\"ellipsisAllowed\":\"false\",\"singleLine\":false")]   // 字串不是布林
    [InlineData("\"ellipsisAllowed\":0,\"singleLine\":false")]           // 數字不是布林
    [InlineData("\"ellipsisAllowed\":null,\"singleLine\":false")]
    [InlineData("\"ellipsisAllowed\":false,\"singleLine\":\"yes\"")]
    public void A_policy_field_that_is_not_a_boolean_is_refused(string fields)
    {
        // "false"（字串）如果被當成「有寫」，下一個人改成 "true" 也照收 —— 閘門開關的型別不能放寬
        Assert.Throws<InvalidDataException>(() =>
            Read("{\"scenarioFormatVersion\":1,\"scenario\":\"s\",\"requiredControls\":[],\"controls\":{\"save\":{" + fields + "}}}"));
    }

    [Fact]
    public void A_list_that_names_the_same_control_twice_is_refused()
    {
        // 同一個鍵寫兩次時 JSON 預設「後面的贏」：前面那條 ellipsisAllowed:false 是 reviewer 看到的，
        // 後面那條 true 才是生效的。那等於在 PR 裡藏一個開關。
        var json = """
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":["save"],
             "controls":{"save":{"ellipsisAllowed":false,"singleLine":false},
                         "save":{"ellipsisAllowed":true,"singleLine":false}}}
            """;
        Assert.ThrowsAny<JsonException>(() => Read(json));
    }

    [Fact]
    public void Malformed_json_is_refused_not_read_as_an_empty_list()
    {
        Assert.ThrowsAny<JsonException>(() => Read("{\"scenario\":\"s\","));
        Assert.ThrowsAny<JsonException>(() => Read(""));
    }

    [Theory]
    [InlineData("偏好設定")]
    [InlineData("prefs ✓")]
    [InlineData("two\nlines")]
    public void A_scenario_name_no_recording_can_carry_is_refused(string scenario)
    {
        // 畫面資料的 combination.scenario 是 nodeId（screen.schema.json）：只收 ASCII 字母、數字與 ._-。
        // 清單寫一個畫面資料不可能帶的情境名，每一次都會變成「清單是給別的情境的」（exit 3），
        // 而那句話看起來像是拿錯了檔案，不像是清單本身寫錯 —— 所以在讀清單的時候就擋。
        // ⚠ 上游 scenario.schema.json 對這一格只要求「非空、不含換行」，比這裡寬；這裡跟著畫面資料走。
        var json = JsonSerializer.Serialize(scenario);
        Assert.Throws<InvalidDataException>(() => Read($$"""{"scenarioFormatVersion":1,"scenario":{{json}},"requiredControls":[]}"""));
    }

    // ── 一份清單四支工具共用 ──────────────────────────────────────────────────
    // scenario.schema.json：「a tool must NOT refuse the whole file over another tool's rules,
    // or one table could never be shared by four tools」。別的工具的欄位多了一格，這支就 exit 2 的話，
    // 使用者只好每支工具各寫一份清單，而四份清單就是四個可以各自偷偷放寬的地方。

    [Fact]
    public void Another_tools_required_rules_do_not_refuse_the_list()
    {
        var policy = Read("""
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":["save"],
             "requiredRules":{"XamlContrast":["text-contrast"],"XamlKeys":["resource-key-resolves"],
                              "XamlA11y":["recorded-missing-name"],"XamlFit":["text-fits"]},
             "controls":{"save":{"ellipsisAllowed":false,"singleLine":true}}}
            """);

        Assert.Equal(new ControlPolicy(EllipsisAllowed: false, SingleLine: true), policy.For("save"));
    }

    [Fact]
    public void Another_tools_policy_field_beside_this_tools_fields_does_not_refuse_the_list()
    {
        // XamlContrast 的 textContrast 跟這支的兩欄寫在同一個控制項底下（共用樣本 expectations.json 就是這樣寫的）
        var policy = Read("""
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":["save"],
             "controls":{"save":{"ellipsisAllowed":true,"singleLine":false,"textContrast":"exempt-logotype"}}}
            """);

        Assert.Equal(new ControlPolicy(EllipsisAllowed: true, SingleLine: false), policy.For("save"));
    }

    [Fact]
    public void The_samples_table_of_the_upstream_repo_does_not_refuse_the_list()
    {
        // samples 是 XamlAudit 自己的期望表、四支消費端都不讀；它跟著清單一起被逐位元組複製過來
        var policy = Read("""
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],
             "samples":{"pass.json":{"text-fits":"missing-measurement"}}}
            """);

        Assert.Empty(policy.Controls);
    }

    // ── 2026-12-24 稽核：照上游綱要讀 ─────────────────────────────────────────

    [Fact]
    public void A_control_that_only_carries_another_tools_field_gets_the_strict_defaults()
    {
        // 以前整份 exit 2（「must state both ellipsisAllowed and singleLine」），一份清單就沒辦法四支共用。
        // 綱要：「Every field is optional and every default is the strict answer」—— 不准切、不要求單行（綱要寫明的預設）。
        var policy = Read("""
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":["save"],
             "controls":{"logo":{"textContrast":"exempt-logotype"},"save":{"singleLine":true}}}
            """);

        Assert.Equal(new ControlPolicy(EllipsisAllowed: false, SingleLine: false), policy.For("logo"));
        Assert.Equal(new ControlPolicy(EllipsisAllowed: false, SingleLine: true), policy.For("save"));
    }

    [Fact]
    public void Its_own_required_rules_are_read_and_an_unknown_one_is_named()
    {
        var known = Read("""
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],
             "requiredRules":{"XamlFit":["text-fits"],"XamlContrast":["no-such-contrast-rule"]}}
            """);
        Assert.Equal(["text-fits"], known.RequiredRules);
        Assert.Empty(known.UnsupportedRules());   // 別支工具的規則不是這支的事

        var typo = Read("""
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":[],
             "requiredRules":{"XamlFit":["text-fits","text-fit-typo"]}}
            """);
        Assert.Equal(["text-fit-typo"], typo.UnsupportedRules());
    }

    [Fact]
    public void The_required_controls_a_recording_left_out_are_named_in_list_order()
    {
        var policy = Read("""
            {"scenarioFormatVersion":1,"scenario":"s","requiredControls":["save","cancel","help","save"]}
            """);

        Assert.Equal(["cancel", "help"], policy.MissingFrom(["save", "other"]));
        Assert.Empty(policy.MissingFrom(["help", "cancel", "save"]));
        Assert.Equal(["save"], policy.MissingFrom(["Save", "cancel", "help"]));   // id 分大小寫
    }

    [Fact]
    public void The_shared_sample_list_reads_with_its_own_rule_supported()
    {
        // 上游逐位元組的副本：四支工具都要讀得進來，而且這支被點名的規則（text-fits）這個版本有
        if (DataFileTests.RepoRoot() is not { } root) return;
        using var input = File.OpenRead(Path.Combine(root, "samples", "shared-screens", "expectations.json"));
        var policy = ScenarioPolicy.Read(input);

        Assert.Equal(["text-fits"], policy.RequiredRules);
        Assert.Empty(policy.UnsupportedRules());
    }
}
