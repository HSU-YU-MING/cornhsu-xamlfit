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
    /// <summary>沒有這個控制項的政策時回 null —— **不是回一個預設值**。
    /// 「沒宣告」要走到「不知道可不可以切」那條路（<see cref="FitGapReason.NoPolicy"/>），
    /// 給預設值就是替使用者決定，而兩個方向都會錯：預設可切 → 漏報；預設不可切 → 對每個沒宣告的控制項開火。</summary>
    public ControlPolicy? For(string controlId) => Controls.TryGetValue(controlId, out var policy) ? policy : null;

    public static ScenarioPolicy Read(Stream input)
    {
        using var document = ScreenSchema.Parse(input);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("scenario", out var scenario) || !ScreenSchema.MatchesDefinition("nodeId", scenario)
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
                if (entry.Value.ValueKind != JsonValueKind.Object
                    || !entry.Value.TryGetProperty("ellipsisAllowed", out var ellipsis)
                    || ellipsis.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
                    || !entry.Value.TryGetProperty("singleLine", out var single)
                    || single.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException(
                        $"the scenario list must state both ellipsisAllowed and singleLine for {entry.Name}");
                policies[entry.Name] = new ControlPolicy(ellipsis.GetBoolean(), single.GetBoolean());
            }
        }

        return new ScenarioPolicy(scenario.GetString()!,
            required.EnumerateArray().Select(id => id.GetString()!).ToList(), policies);
    }
}
