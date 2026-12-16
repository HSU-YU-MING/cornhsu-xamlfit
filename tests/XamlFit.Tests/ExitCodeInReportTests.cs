using System.Text.Json;
using XamlFit.Core.Analysis;
using XamlFit.Core.Report;

namespace XamlFit.Tests;

/// <summary>
/// 報告要帶這一次的退出碼。
///
/// 為什麼要測：語料凍結（<c>scripts/corpus-freeze.mjs</c>）從報告讀退出碼，而退出碼是
/// 判定結果裡最該凍的那一個。少了這個欄位的話，凍結腳本要嘛另外存一個 <c>.exit</c> 檔
/// （跑掛掉的時候會留著上一輪的值），要嘛照 <c>resolution</c> 與 <c>--min-coverage</c>
/// 自己重算 —— 那等於把閘門的規則抄第二份，而兩份遲早會分家。
/// </summary>
public class ExitCodeInReportTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void The_budget_report_records_the_exit_code(int code)
    {
        var json = BudgetReport.ToJson(new BudgetResult(new BudgetSummary(), []), "test", code);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(code, doc.RootElement.GetProperty("exitCode").GetInt32());
        Assert.Equal("budget", doc.RootElement.GetProperty("mode").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void The_check_report_records_the_exit_code(int code)
    {
        var json = CheckReport.ToJson(new CheckResult(new CheckSummary(), []), [], "test", code);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(code, doc.RootElement.GetProperty("exitCode").GetInt32());
    }
}
