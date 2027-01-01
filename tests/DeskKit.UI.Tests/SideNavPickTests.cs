using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

namespace DeskKit.UI.Tests;

// 按 Ctrl 或 Shift 選起來好幾列
public sealed partial class SideNavTests
{
    private const RawInputModifiers Ctrl = RawInputModifiers.Control;
    private const RawInputModifiers Shift = RawInputModifiers.Shift;

    /// <summary>一開始在哪一頁、按著什麼點了哪些列、選起來的是哪些。</summary>
    public static TheoryData<string, (string Row, RawInputModifiers Keys)[], string> Picks => new()
    {
        { "全部筆記", [("工作", Ctrl)], "工作" },
        { "全部筆記", [("封存", Ctrl), ("工作", Ctrl)], "工作 封存" },
        { "全部筆記", [("封存", Ctrl), ("工作", Ctrl), ("封存", Ctrl)], "工作" },

        // 現在這一頁看起來就是選著的
        { "工作", [("封存", Ctrl)], "工作 封存" },
        { "工作", [("工作", Ctrl)], "工作" },

        // 一整段，中間的群組標題不算
        { "工作", [("封存", Shift)], "工作 生活 封存" },
        { "封存", [("工作", Shift)], "工作 生活 封存" },
        { "工作", [("封存", Shift), ("生活", Shift)], "工作 生活" },
        { "全部筆記", [("生活", Shift)], "工作 生活" },
        { "全部筆記", [("封存", Ctrl), ("生活", Shift)], "生活 封存" },
        { "全部筆記", [("工作", Ctrl), ("封存", Ctrl), ("生活", Shift | Ctrl)], "工作 生活 封存" },

        // 固定的和群組不能選，就是一般的點
        { "工作", [("封存", Ctrl), ("設定", Ctrl)], "" },
        { "工作", [("封存", Ctrl), ("資料夾", Shift)], "" },
        { "工作", [("封存", Ctrl), ("生活", RawInputModifiers.None)], "" },
    };

    [Theory]
    [MemberData(nameof(Picks))]
    public Task Clicks_PickRows(string page, (string Row, RawInputModifiers Keys)[] clicks, string expected) => OnNav((window, notes) =>
    {
        window.Click(window.Row(page));
        foreach (var (row, keys) in clicks) window.Click(window.Row(row), keys);

        Assert.Equal(expected, string.Join(" ", window.Nav.PickedItems.Select(i => i.Text)));
        Assert.Equal(expected, string.Join(" ", window.Rows().Where(r => r.Classes.Contains("picked")).Select(r => NavWindow.TextOf(r).Text)));
        Assert.All(window.Nav.PickedItems, item => Assert.Equal("已選取", AutomationProperties.GetHelpText(window.Row(item.Text))));

        // 選起來不會換頁
        if (expected.Length > 0) Assert.Equal(page, window.Nav.SelectedItem!.Text);
        else Assert.Equal(clicks[^1].Row, window.Nav.SelectedItem!.Text);
    });

    [Fact]
    public Task Picked_GoesAway_WithEscape_AndAClickAnywhere() => OnNav((window, notes) =>
    {
        void Pick()
        {
            window.Click(window.Row("工作"), Ctrl);
            Assert.NotEmpty(window.Nav.PickedItems);
        }

        Pick();
        window.Press(PhysicalKey.Escape);
        Assert.Empty(window.Nav.PickedItems);

        Pick();
        window.Click(window.Other);
        Assert.Empty(window.Nav.PickedItems);

        // 選單裡空白的地方
        Pick();
        var empty = new Point(Shown.WholeArea(window.Nav).Center.X, Shown.Area(window.Row("設定")).Top - 30);
        window.MouseDown(empty, MouseButton.Left);
        window.MouseUp(empty, MouseButton.Left);
        Assert.Empty(window.Nav.PickedItems);

        Pick();
        window.Press(PhysicalKey.ArrowDown);
        Assert.Empty(window.Nav.PickedItems);
    });

    [Fact]
    public Task Keyboard_PicksToo() => OnNav((window, notes) =>
    {
        window.Click(window.Row("工作"));
        window.Press(PhysicalKey.ArrowDown, Shift);
        window.Press(PhysicalKey.ArrowDown, Shift);
        Assert.Equal([notes.Work, notes.Life, notes.Archive], window.Nav.PickedItems);
        Assert.Same(window.Row("封存"), window.Focused);

        window.Press(PhysicalKey.ArrowUp, Shift);
        Assert.Equal([notes.Work, notes.Life], window.Nav.PickedItems);
        window.Press(PhysicalKey.Space, Ctrl);
        Assert.Equal([notes.Work], window.Nav.PickedItems);
        Assert.Same(notes.Work, window.Nav.SelectedItem);
    });

    // 看不到的不能留著，不然會動到使用者不知道的東西
    [Fact]
    public Task Picked_OnlyKeepsWhatIsShown() => OnNav((window, notes) =>
    {
        window.Click(window.Row("工作"), Ctrl);
        window.Click(window.Row("封存"), Ctrl);
        notes.Folders.IsExpanded = false;
        window.UpdateLayout();
        Assert.Equal([notes.Archive], window.Nav.PickedItems);

        notes.Items.Remove(notes.Archive);
        window.UpdateLayout();
        Assert.Empty(window.Nav.PickedItems);
    });

    // 在選起來的其中一列按右鍵是對全部。在別的列按就只對那一列
    [Fact]
    public Task Menu_IsForAllThePickedRows() => OnNav((window, notes) =>
    {
        var requests = new List<SideNavMenuRequest>();
        window.Nav.MenuRequested += (_, request) => requests.Add(request);
        window.Click(window.Row("工作"), Ctrl);
        window.Click(window.Row("封存"), Ctrl);

        RightClick(window, window.Row("封存"));
        Assert.Equal([notes.Work, notes.Archive], requests[^1].Items);
        Assert.Same(notes.Archive, requests[^1].Item);
        Assert.Equal(2, window.Nav.PickedItems.Count);

        RightClick(window, window.Row("生活"));
        Assert.Equal([notes.Life], requests[^1].Items);
        Assert.Empty(window.Nav.PickedItems);
    });

    // 拖其中一列，全部一起動，照原本的順序排在一起
    [Fact]
    public Task Dragging_MovesAllThePickedRows() => OnDrops((window, notes, drops) =>
    {
        notes.Items.Insert(3, new SideNavItem("trip", "旅行") { CanDrag = true });
        window.Click(window.Row("工作"), Ctrl);
        window.Click(window.Row("封存"), Ctrl);

        var from = window.Press(window.Row("封存"));
        window.MoveTo(from + new Point(0, 8));
        window.MoveTo(from + new Point(0, 100));
        Assert.Equal("資料夾 生活 旅行 工作 封存", Order(window));
        Assert.Equal(Shown.Area(window.Row("工作")).Bottom + Gap, Shown.Area(window.Row("封存")).Top, 0.5);
        window.MouseUp(from + new Point(0, 100), MouseButton.Left);

        var drop = Assert.Single(drops);
        Assert.Equal([notes.Work, notes.Archive], drop.Items);
        Assert.Equal(("旅行", SideNavPlace.After), (drop.Target.Text, drop.Place));

        // 放開之後還選著，可以接著做別的
        Assert.Equal(2, window.Nav.PickedItems.Count);
    });

    // 拖的不是選起來的那些，就只動那一列
    [Fact]
    public Task Dragging_AnotherRow_DropsThePick() => OnDrops((window, notes, drops) =>
    {
        window.Click(window.Row("工作"), Ctrl);
        window.Drag(window.Row("封存"), At(window, "資料夾", 0));

        Assert.Equal([notes.Archive], Assert.Single(drops).Items);
        Assert.Empty(window.Nav.PickedItems);
    });
}
