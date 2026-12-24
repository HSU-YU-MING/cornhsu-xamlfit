using System.Text.Json;

namespace XamlFit.Core.Measured;

/// <summary>一個控制項的政策：這裡可不可以切、是不是單行。</summary>
public sealed record ControlPolicy(bool EllipsisAllowed, bool SingleLine);

/// <summary>
/// 情境清單 —— **政策的唯一來源**。
///
/// ⚠ 共用格式的 <c>controls[]</c> 裡也有 <c>ellipsisAllowed</c> 與 <c>singleLine</c>，
/// 這支工具一個都不採信（見 <see cref="RecordedControl.HasPolicyFields"/>）。理由：那是政策，
/// 不是觀測。政策放在執行資料裡等於讓**匯出端**決定哪裡可以放過 —— 想讓閘門變綠，改一個布林就行，
/// 而且 code review 看不到（執行資料是機器產的，沒人逐欄讀）。
///
/// 政策只能來自版控裡的這份清單，改它要過 PR（開工指令 §2 第 5 點）。
/// 執行資料只採信觀測事實：<c>clipped</c>、實際行數、實際高度。
/// </summary>
public sealed record ScenarioPolicy(string Scenario, IReadOnlyList<string> RequiredControls,
    IReadOnlyDictionary<string, ControlPolicy> Controls)
{
    /// <summary>這支工具在 <c>requiredRules</c> 裡的名字。</summary>
    public const string ToolName = "XamlFit";

    /// <summary>這支工具量測入口唯一的規則（共用樣本 <c>expectations.json</c> 的 <c>requiredRules.XamlFit</c>）。
    /// <c>requiredRules</c> 要別的，就是這個版本給不出來。</summary>
    public const string RuleName = "text-fits";

    /// <summary>清單點名要這支工具判的規則（<c>requiredRules.XamlFit</c>）。沒有那一欄就是空的。</summary>
    public IReadOnlyList<string> RequiredRules { get; init; } = [];

    /// <summary>沒有這個控制項的政策時回 null —— **不是回一個預設值**。
    /// 「沒宣告」要走到「不知道可不可以切」那條路（<see cref="FitGapReason.NoPolicy"/>），
    /// 給預設值就是替使用者決定，而兩個方向都會錯：預設可切 → 漏報；預設不可切 → 對每個沒宣告的控制項開火。
    /// ⚠ 這跟「宣告了這個控制項、但沒寫這支工具的欄位」不是同一件事 —— 那種取最嚴的預設（見 <see cref="Read"/>）。</summary>
    public ControlPolicy? For(string controlId) => Controls.TryGetValue(controlId, out var policy) ? policy : null;

    /// <summary>這份清單裡，<paramref name="recorded"/> 沒交出來的必要控制項（照清單的順序、去重）。</summary>
    public IReadOnlyList<string> MissingFrom(IEnumerable<string> recorded)
    {
        var seen = new HashSet<string>(recorded, StringComparer.Ordinal);
        return RequiredControls.Where(id => !seen.Contains(id)).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>清單點名的規則裡，這個版本給不出來的那些。</summary>
    public IReadOnlyList<string> UnsupportedRules() =>
        RequiredRules.Where(r => r != RuleName).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// 讀一份情境清單。讀不懂就丟 <see cref="InvalidDataException"/>，呼叫端轉成 exit 2。
    ///
    /// ⚠ 照上游 <c>scenario.schema.json</c>（四支同一套，2026-12-24 定的）：
    /// <list type="bullet">
    /// <item><c>scenarioFormatVersion</c> 必填、只收 1。讀不懂版本的消費端會**讀錯**而不是拒收 —— 綱要的原話。</item>
    /// <item><c>requiredControls</c> 必填（可以是空陣列）。少交控制項由呼叫端擋成 exit 3。</item>
    /// <item><c>controls</c> 底下每一欄都可以省略，省略就取最嚴的值：<c>ellipsisAllowed</c> false、<c>singleLine</c> false
    ///   （綱要寫明的預設）。只寫了別支工具欄位（例如 XamlContrast 的 <c>textContrast</c>）的控制項**不是錯** ——
    ///   以前整份 exit 2，一份清單就沒辦法四支共用。寫了但型別不對照樣 exit 2：閘門開關的型別不能放寬。</item>
    /// <item><c>requiredRules</c> 只讀自己那一欄；別支的不碰（「讀不懂就拒收」會讓四支共用一張表變成不可能）。</item>
    /// </list>
    /// </summary>
    public static ScenarioPolicy Read(Stream input)
    {
        using var document = ScreenSchema.Parse(input);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("the scenario list must be a JSON object");
        if (!root.TryGetProperty("scenarioFormatVersion", out var version)
            || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var v) || v != 1)
            throw new InvalidDataException(
                "the scenario list must carry \"scenarioFormatVersion\": 1 (this version of XamlFit reads only version 1)");
        if (!root.TryGetProperty("scenario", out var scenario) || !ScreenSchema.MatchesDefinition("nodeId", scenario)
            || !root.TryGetProperty("requiredControls", out var required) || required.ValueKind != JsonValueKind.Array
            || required.EnumerateArray().Any(id => !ScreenSchema.MatchesDefinition("nodeId", id)))
            throw new InvalidDataException("expected a scenario and a requiredControls array of control IDs");

        var policies = new Dictionary<string, ControlPolicy>(StringComparer.Ordinal);
        if (root.TryGetProperty("controls", out var controls))
        {
            if (controls.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("expected controls to be an object keyed by control ID");
            foreach (var entry in controls.EnumerateObject())
            {
                // 鍵要跟畫面資料的 controls[].id 同一套寫法，不然政策永遠配不上任何控制項、而且沒人會發現。
                if (!ScreenSchema.MatchesDefinition("nodeId", JsonDocument.Parse(JsonSerializer.Serialize(entry.Name)).RootElement))
                    throw new InvalidDataException($"invalid control ID in the scenario list: {entry.Name}");
                if (entry.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException($"the scenario list's policy for {entry.Name} must be an object");
                policies[entry.Name] = new ControlPolicy(
                    Flag(entry.Value, "ellipsisAllowed", entry.Name), Flag(entry.Value, "singleLine", entry.Name));
            }
        }

        return new ScenarioPolicy(scenario.GetString()!,
            required.EnumerateArray().Select(id => id.GetString()!).ToList(), policies)
        {
            RequiredRules = ReadOwnRules(root),
        };
    }

    /// <summary>沒寫 → false（最嚴的值，綱要寫明的預設）；寫了就一定要是布林。</summary>
    private static bool Flag(JsonElement policy, string name, string control)
    {
        if (!policy.TryGetProperty(name, out var value)) return false;
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new InvalidDataException($"the scenario list's {name} for {control} must be true or false"),
        };
    }

    private static List<string> ReadOwnRules(JsonElement root)
    {
        if (!root.TryGetProperty("requiredRules", out var byTool)) return [];
        if (byTool.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("the scenario list's requiredRules must be an object keyed by tool name");
        if (!byTool.TryGetProperty(ToolName, out var mine)) return [];
        if (mine.ValueKind != JsonValueKind.Array || mine.GetArrayLength() == 0
            || mine.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.String || r.GetString()!.Length == 0))
            throw new InvalidDataException($"the scenario list's requiredRules.{ToolName} must be a non-empty array of rule names");
        return [.. mine.EnumerateArray().Select(r => r.GetString()!)];
    }
}
