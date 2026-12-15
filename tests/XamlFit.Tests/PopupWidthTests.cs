using XamlFit.Core.Layout;
using static XamlFit.Tests.Kit;

namespace XamlFit.Tests;

/// <summary>
/// 回報 2 §3-3（ZeroCel：MenuItem 150、ContextMenu 36、Popup 9 處）：快顯跟著內容變寬、不裁切，所以預設不檢查；
/// 使用者宣告 <c>popupMaxWidth</c> 之後，快顯裡的文字拿它當上界，扣掉 LayoutOracle --popups 在真的視窗裡量到的快顯內距
/// （ContextMenu 13、ToolTip 14、子選單的 Popup 6、裸 Popup 0；MenuItem 子項 85）。
/// </summary>
public class PopupWidthTests
{
    private const string ContextMenuItem = "<ContextMenu><MenuItem x:Name=\"probe\" Header=\"Save\"/></ContextMenu>";

    [Fact]
    public void Popups_are_not_checked_unless_a_maximum_is_declared()
    {
        Assert.Equal(WidthStatus.NoDeclaredLimit, In(ContextMenuItem).Status);
        Assert.Equal(WidthStatus.NoDeclaredLimit, In("<Popup><TextBlock x:Name=\"probe\"/></Popup>").Status);
        Assert.Equal(WidthStatus.NoDeclaredLimit, In("<Button Content=\"x\"><Button.ToolTip><TextBlock x:Name=\"probe\"/></Button.ToolTip></Button>").Status);
    }

    [Fact]
    public void A_context_menu_item_is_held_to_the_declared_width_minus_menu_and_item_chrome()
    {
        var w = In(ContextMenuItem, popupMaxWidth: 300);
        Assert.Equal(WidthStatus.Known, w.Status);
        Assert.Equal(300 - 13 - 85, w.Px, 3);
        Assert.Contains("popupMaxWidth", w.BoundSource);
    }

    [Fact]
    public void A_submenu_item_is_held_to_the_declared_width_minus_the_submenu_popup_chrome()
    {
        var w = In("<Menu><MenuItem Header=\"File\"><MenuItem x:Name=\"probe\" Header=\"Save\"/></MenuItem></Menu>", popupMaxWidth: 300);
        Assert.Equal(WidthStatus.Known, w.Status);
        Assert.Equal(300 - 6 - 85, w.Px, 3);
    }

    [Fact]
    public void A_menu_bar_item_is_still_unbounded()
    {
        // 選單列的項目放不下會換列，不會被裁
        var w = In("<Menu><MenuItem x:Name=\"probe\" Header=\"File\"/></Menu>", popupMaxWidth: 300);
        Assert.Equal(WidthStatus.NoDeclaredLimit, w.Status);
    }

    [Fact]
    public void A_tool_tip_element_and_an_implicit_tool_tip_get_the_same_chrome()
    {
        var explicitTip = In("<Button Content=\"x\"><Button.ToolTip><ToolTip><TextBlock x:Name=\"probe\"/></ToolTip></Button.ToolTip></Button>", popupMaxWidth: 300);
        var implicitTip = In("<Button Content=\"x\"><Button.ToolTip><TextBlock x:Name=\"probe\"/></Button.ToolTip></Button>", popupMaxWidth: 300);
        Assert.Equal(300 - 14, explicitTip.Px, 3);
        Assert.Equal(300 - 14, implicitTip.Px, 3);
    }

    [Fact]
    public void A_bare_popup_has_no_chrome_of_its_own()
    {
        var w = In("<Popup><Border Padding=\"5,0\"><TextBlock x:Name=\"probe\"/></Border></Popup>", popupMaxWidth: 300);
        Assert.Equal(290, w.Px, 3);
    }

    [Fact]
    public void A_width_inside_the_popup_still_wins_when_narrower()
    {
        var w = In("<Popup><Border Width=\"120\"><TextBlock x:Name=\"probe\"/></Border></Popup>", popupMaxWidth: 300);
        Assert.Equal(120, w.Px, 3);
    }

    [Fact]
    public void The_header_of_a_menu_item_is_in_the_item_not_in_a_submenu()
    {
        // <MenuItem.Header> 裡的文字畫在那個項目上；它所屬的 ContextMenu 才是快顯
        var w = In("<ContextMenu><MenuItem><MenuItem.Header><TextBlock x:Name=\"probe\"/></MenuItem.Header></MenuItem></ContextMenu>", popupMaxWidth: 300);
        Assert.Equal(WidthStatus.Known, w.Status);
        Assert.Equal(300 - 13 - 85, w.Px, 3);   // 跟 Header="Save" 寫在屬性上一樣：MenuItem 的內容就是 Header
    }

    // 沒宣告 popupMaxWidth 的時候，原因那句話要**說得出逃生口**：這一格查得了，只是要先宣告一個上界。
    // ZeroCel 回報裡標成低優先的就是這一條 —— 判定沒問題，是那句話少了下一步。
    // ⚠ 判定一個位元都沒動：照舊 NoDeclaredLimit（上面那條測試釘著），改的只有 Reason。
    [Fact]
    public void A_popup_with_no_declared_maximum_says_how_to_get_it_checked()
    {
        foreach (var markup in new[]
        {
            ContextMenuItem,
            "<Popup><TextBlock x:Name=\"probe\"/></Popup>",
            "<Button Content=\"x\"><Button.ToolTip><TextBlock x:Name=\"probe\"/></Button.ToolTip></Button>",
        })
        {
            var w = In(markup);
            Assert.Equal(WidthStatus.NoDeclaredLimit, w.Status);
            Assert.Contains("declare popupMaxWidth", w.Reason, StringComparison.Ordinal);
        }
    }

    // ⚠ 反面才是這條規則真正的內容：**不是每一種「依內容決定大小」都靠宣告上界解得開**。
    // ToolBar 放不下的項目會收進溢位選單（根本不是裁切），對它說「宣告 popupMaxWidth」是錯的指路 ——
    // 而錯的指路比沒有指路糟：使用者會去設一個對這一格毫無作用的設定，然後以為查過了。
    [Fact]
    public void A_toolbar_is_not_told_to_declare_a_popup_maximum()
    {
        var w = In("<ToolBar><Button x:Name=\"probe\" Content=\"Save\"/></ToolBar>");
        Assert.Equal(WidthStatus.NoDeclaredLimit, w.Status);
        Assert.DoesNotContain("popupMaxWidth", w.Reason, StringComparison.Ordinal);
    }
}
