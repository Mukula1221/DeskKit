using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeskKit.UI.Tests;

// 拖動、改名、打開選單
public sealed partial class SideNavTests
{
    private const double RowHeight = 36;
    private const double HeaderHeight = 28;
    private const double Gap = 2;
    private const double Line = 13;

    /// <summary>
    /// 拖動的列、往下拖多遠、放在哪裡、拖的時候畫面上的順序。一開始是「資料夾（工作、生活）」和下面的「封存」，中間有一條線。
    /// </summary>
    public static TheoryData<string, double, string, SideNavPlace, string> Drops => new()
    {
        // 往上過了一半就換位置。先在群組外面，再進到群組裡
        { "封存", -(Line * 0.6), "資料夾", SideNavPlace.Into, "資料夾 工作 生活 封存" },
        { "封存", -(Line + (RowHeight + Gap) * 0.6), "生活", SideNavPlace.Before, "資料夾 工作 封存 生活" },
        { "封存", -(Line + (RowHeight + Gap) * 1.6), "工作", SideNavPlace.Before, "資料夾 封存 工作 生活" },
        { "封存", -(Line + (RowHeight + Gap) * 2 + (HeaderHeight + Gap) * 0.6), "資料夾", SideNavPlace.Before, "封存 資料夾 工作 生活" },
        { "工作", (RowHeight + Gap) * 0.6, "資料夾", SideNavPlace.Into, "資料夾 生活 工作 封存" },
        { "工作", (RowHeight + Gap) + Line * 0.6, "封存", SideNavPlace.Before, "資料夾 生活 工作 封存" },
        { "工作", (RowHeight + Gap) * 1.6 + Line, "封存", SideNavPlace.After, "資料夾 生活 封存 工作" },
        { "工作", -(HeaderHeight + Gap) * 0.6, "資料夾", SideNavPlace.Before, "工作 資料夾 生活 封存" },
        { "資料夾", (RowHeight + Gap) * 0.6, "封存", SideNavPlace.After, "封存 資料夾 工作 生活" },
    };

    // 別的列在放開之前就讓出位置
    [Theory]
    [MemberData(nameof(Drops))]
    public Task Drag_MovesTheOthers_ThenSaysWhereItGoes(string row, double distance, string target, SideNavPlace place, string order) => OnDrops((window, notes, drops) =>
    {
        var at = window.Press(window.Row(row)) + new Point(0, distance);
        window.MoveTo(at);

        Assert.Equal(order, Order(window));
        Assert.Empty(drops);
        window.MouseUp(at, MouseButton.Left);

        var drop = Assert.Single(drops);
        Assert.Equal((row, target, place), (Assert.Single(drop.Items).Text, drop.Target.Text, drop.Place));

        // 程式沒有照著改，所以回到原本的樣子
        Assert.Equal("資料夾 工作 生活 封存", Order(window));
        Assert.Same(notes.All, window.Nav.SelectedItem);
    });

    // 拖的列畫在滑鼠那裡，不會超出可以放的範圍
    [Fact]
    public Task Drag_FollowsThePointer_WithinTheMiddle() => OnDrops((window, notes, drops) =>
    {
        var old = Shown.Area(window.Row("封存")).Top;
        var from = window.Press(window.Row("封存"));
        foreach (var distance in new[] { -10.0, -25, -60, -40 })
        {
            window.MoveTo(from + new Point(30, distance));
            Assert.Contains("dragging", window.Row("封存").Classes);
            Assert.Equal(old + distance, Shown.Area(window.Row("封存")).Top, 0.5);
        }

        window.MoveTo(from + new Point(0, -400));
        Assert.Equal(Shown.WholeArea(window.Row("全部筆記")).Bottom + Line, Shown.Area(window.Row("封存")).Top, 2);
        window.MoveTo(from + new Point(0, 400));
        Assert.Equal(old, Shown.Area(window.Row("封存")).Top, 0.5);
        window.MouseUp(from + new Point(0, 400), MouseButton.Left);
        Assert.Empty(drops);
        Assert.DoesNotContain("dragging", window.Row("封存").Classes);
    });

    // 放進群組時，群組的標題看得出來
    [Fact]
    public Task Drag_IntoAGroup_MarksTheGroup() => OnDrops((window, notes, drops) =>
    {
        var from = window.Press(window.Row("封存"));
        window.MoveTo(from + new Point(0, -50));
        Assert.Contains("drop", window.Row("資料夾").Classes);

        window.MoveTo(from + new Point(0, -400));
        Assert.DoesNotContain("drop", window.Row("資料夾").Classes);
        window.MoveTo(from + new Point(0, -50));
        window.MouseUp(from + new Point(0, -50), MouseButton.Left);
        Assert.DoesNotContain("drop", window.Row("資料夾").Classes);
    });

    // 兩個疊在一起也只是換順序。收合的群組整個當成一列
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Drag_OverAClosedGroup_OnlyChangesTheOrder(bool isMini) => OnDrops((window, notes, drops) =>
    {
        if (isMini) window.Nav.IsCollapsed = true;
        else notes.Folders.IsExpanded = false;
        var at = window.Press(window.Row("封存"));
        for (var i = 0; i < 12; i++) window.MoveTo(at += new Point(0, -4));
        window.MouseUp(at, MouseButton.Left);

        var drop = Assert.Single(drops);
        Assert.Equal((notes.Folders, SideNavPlace.Before), (drop.Target, drop.Place));
        Assert.Null(window.Flyout);
    }, canCollapse: true);

    // 程式照著改的話，放開之後不會再跳來跳去
    [Fact]
    public Task Drop_WhenTheProgramMovesIt_StaysThere() => OnDrops((window, notes, drops) =>
    {
        window.Nav.Dropped += (_, drop) =>
        {
            notes.Items.Remove(notes.Archive);
            notes.Folders.Children.Insert(1, notes.Archive);
        };
        var from = window.Press(window.Row("封存"));
        window.MoveTo(from + new Point(0, -40));
        window.MouseUp(from + new Point(0, -40), MouseButton.Left);

        Assert.Equal("資料夾 工作 封存 生活", Order(window));
        Assert.Equal(Shown.Area(window.Row("工作")).Bottom + Gap, Shown.Area(window.Row("封存")).Top, 0.5);
    });

    [Fact]
    public Task Escape_PutsItBack() => OnDrops((window, notes, drops) =>
    {
        var from = window.Press(window.Row("封存"));
        window.MoveTo(from + new Point(0, -60));
        Assert.NotEqual("資料夾 工作 生活 封存", Order(window));

        window.Press(PhysicalKey.Escape);
        Assert.Equal("資料夾 工作 生活 封存", Order(window));
        window.MouseUp(from + new Point(0, -60), MouseButton.Left);

        Assert.Empty(drops);
        Assert.DoesNotContain(window.Rows(), r => r.Classes.Contains("dragging") || r.Classes.Contains("drop"));
        Assert.Same(notes.All, window.Nav.SelectedItem);
    });

    // 拖到一半時插件裝好了，原本算好的空位就不對了
    [Fact]
    public Task ChangingTheItems_StopsTheDrag() => OnDrops((window, notes, drops) =>
    {
        var from = window.Press(window.Row("封存"));
        window.MoveTo(from + new Point(0, -60));
        notes.Folders.Children.Add(new SideNavItem("new", "旅行") { CanDrag = true });
        window.MoveTo(from + new Point(0, -64));
        window.MouseUp(from + new Point(0, -64), MouseButton.Left);

        Assert.Empty(drops);
        Assert.Equal("資料夾 工作 生活 旅行 封存", Order(window));
    });

    // 點的時候手抖一下，或拖出去又放回原本的地方，還是點了那一列
    [Theory]
    [InlineData(4)]
    [InlineData(14)]
    public Task BackInPlace_IsAClick(double distance) => OnDrops((window, notes, drops) =>
    {
        var invoked = new List<SideNavItem>();
        window.Nav.ItemInvoked += (_, item) => invoked.Add(item);

        var at = window.Press(window.Row("封存"));
        window.MoveTo(at + new Point(0, distance));
        window.MouseUp(at + new Point(0, distance), MouseButton.Left);

        Assert.Same(notes.Archive, window.Nav.SelectedItem);
        Assert.Equal([notes.Archive], invoked);
        Assert.Empty(drops);
    });

    // 按住時跳出別的視窗，放開的訊息收不到。之後滑鼠只是經過，不能變成在拖
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task MovingWithoutTheButton_IsNotADrag(bool hasStarted) => OnDrops((window, notes, drops) =>
    {
        var from = window.Press(window.Row("封存"));
        if (hasStarted) window.MoveTo(from + new Point(0, -60));
        window.MouseMove(from + new Point(0, -30));

        Assert.DoesNotContain("dragging", window.Row("封存").Classes);
        Assert.Equal("資料夾 工作 生活 封存", Order(window));
        window.MouseUp(from + new Point(0, -30), MouseButton.Left);
        Assert.Empty(drops);
    });

    // 手指按住才是拖，不然沒辦法捲動。按住不動再放開是打開選單
    [Fact]
    public Task Touch_NeedsToHoldFirst() => OnDrops((window, notes, drops) =>
    {
        var requests = new List<SideNavMenuRequest>();
        window.Nav.MenuRequested += (_, request) => requests.Add(request);
        var at = Shown.Area(window.Row("封存")).Center;
        var touch = window.TouchBegin(at);
        window.TouchMove(touch, at + new Point(0, -60));
        Assert.DoesNotContain("dragging", window.Row("封存").Classes);
        window.TouchEnd(touch, at + new Point(0, -60));
        Assert.Empty(drops);

        touch = window.TouchBegin(at);
        HeadlessApp.RunDispatcherFor(TimeSpan.FromMilliseconds(350));
        window.TouchEnd(touch, at);
        Assert.Equal([notes.Archive], Assert.Single(requests).Items);
        HeadlessApp.RunDispatcherFor(TimeSpan.FromMilliseconds(700));
        Assert.Single(requests);

        touch = window.TouchBegin(at);
        HeadlessApp.RunDispatcherFor(TimeSpan.FromMilliseconds(350));
        window.TouchMove(touch, at + new Point(0, -60));
        window.TouchEnd(touch, at + new Point(0, -60));
        Assert.Equal(SideNavPlace.Before, Assert.Single(drops).Place);
        Assert.Single(requests);
    });

    [Fact]
    public Task OnlyRowsThatCanDrag_Move() => OnDrops((window, notes, drops) =>
    {
        window.Drag(window.Row("設定"), At(window, "封存", 0.1));
        window.Drag(window.Row("全部筆記"), At(window, "封存", 0.1));

        Assert.Empty(drops);
    });

    // 不能拖的列排在後面時，拖的列不會跑到它們後面
    [Fact]
    public Task Drag_StaysBeforeRowsThatCannotMove() => HeadlessApp.Run(() =>
    {
        List<SideNavItem> items = [new("1", "第一") { CanDrag = true }, new("2", "第二") { CanDrag = true }, new("3", "壞掉的")];
        using var window = new NavWindow(items, items[0]);
        var drops = new List<SideNavDrop>();
        window.Nav.Dropped += (_, drop) => drops.Add(drop);
        var from = window.Press(window.Row("第一"));
        window.MoveTo(from + new Point(0, 300));
        window.MouseUp(from + new Point(0, 300), MouseButton.Left);

        Assert.Equal((items[1], SideNavPlace.After), (Assert.Single(drops).Target, drops[0].Place));
    });

    // 別的列滑過去，拖的列放開之後滑進空位。沒有動畫時都直接到
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Drag_Slides_OnlyWithMotion(bool motion) => OnDrops((window, notes, drops) =>
    {
        window.Look.Motion = motion;
        var (archive, life) = (Shown.Area(window.Row("封存")).Top, Shown.Area(window.Row("生活")).Top);
        var from = window.Press(window.Row("封存"));
        var others = RecordShifts(SlotOf(window.Row("生活")));
        window.MoveTo(from + new Point(0, -45));

        HeadlessApp.PlayAnimationsUntil(() => Math.Abs(Shown.Area(window.Row("生活")).Top - life - RowHeight - Gap) < 0.5);

        // 從原本的地方開始滑，不會先跳到別的地方
        Assert.Equal(motion, others.Exists(s => s < -1));
        Assert.All(others, s => Assert.InRange(s, -(RowHeight + Gap) - 0.5, 0));
        HeadlessApp.PlayAnimationsUntil(() => Math.Abs(Shown.Area(window.Row("封存")).Top - archive + 45) < 0.5);

        var own = RecordShifts((Visual)window.Row("封存").GetVisualParent()!);
        window.MouseUp(from + new Point(0, -45), MouseButton.Left);
        HeadlessApp.PlayAnimationsUntil(() => Math.Abs(Shown.Area(window.Row("封存")).Top - archive) < 0.5 && Math.Abs(Shown.Area(window.Row("生活")).Top - life) < 0.5);
        Assert.Equal(motion, own.Exists(s => s is < -1 and > -45));
    });

    [Fact]
    public Task DraggingToTheEdge_Scrolls() => HeadlessApp.Run(() =>
    {
        var items = Enumerable.Range(1, 30).Select(i => new SideNavItem($"{i}", $"第 {i} 本") { CanDrag = true }).ToList();
        using var window = new NavWindow(items, items[0], height: 300);
        var drops = new List<SideNavDrop>();
        window.Nav.Dropped += (_, drop) => drops.Add(drop);

        window.Press(window.Row("第 1 本"));
        var bottom = new Point(60, Shown.WholeArea(window.Nav).Bottom - 6);
        window.MoveTo(bottom);

        // 一格一格捲到最下面，平常 3 秒。GitHub 的 Mac 忙的時候會超過 6 秒
        HeadlessApp.PlayAnimationsUntil(() => Shown.Area(window.Row("第 30 本")).Height >= 36, seconds: 30);
        window.MoveTo(bottom + new Point(0, 20));
        window.MouseUp(bottom + new Point(0, 20), MouseButton.Left);

        Assert.Equal((items[^1], SideNavPlace.After), (Assert.Single(drops).Target, drops[0].Place));
    });

    [Theory]
    [InlineData(PhysicalKey.Enter, "專案")]
    [InlineData(PhysicalKey.Escape, null)]
    public Task Rename_EndsWithAKey(PhysicalKey key, string? expected) => OnNav((window, notes) =>
    {
        var renamed = new List<SideNavRename>();
        window.Nav.Renamed += (_, rename) => renamed.Add(rename);

        window.Nav.Rename(notes.Folders, maxLength: 10);
        var input = InputOf(window);
        Assert.Same(input, window.Focused);
        Assert.Equal("資料夾", input.SelectedText);
        Assert.Equal(10, input.MaxLength);
        window.KeyTextInput(" 專案 ");
        window.Press(key);

        Assert.Equal(expected is null ? [] : [new SideNavRename(notes.Folders, expected)], renamed);
        Assert.Empty(window.GetVisualDescendants().OfType<TextBox>());
        Assert.Same(window.Row("資料夾"), window.Focused);
        Assert.Equal("資料夾", notes.Folders.Text);
    });

    // 點別的地方也算改好。清空、沒有改的不算
    [Theory]
    [InlineData("專案", true)]
    [InlineData("  ", false)]
    [InlineData("資料夾", false)]
    public Task Rename_EndsWhenTheFocusLeaves(string text, bool isRenamed) => OnNav((window, notes) =>
    {
        var renamed = new List<SideNavRename>();
        window.Nav.Renamed += (_, rename) => renamed.Add(rename);

        window.Nav.Rename(notes.Folders);
        window.KeyTextInput(text);
        window.Other.Focus();

        Assert.Equal(isRenamed ? [new SideNavRename(notes.Folders, text)] : [], renamed);
        Assert.Empty(window.GetVisualDescendants().OfType<TextBox>());
    });

    // 空白的地方不能有焦點，輸入框不會自己失去焦點
    [Theory]
    [InlineData("專案", true)]
    [InlineData("", false)]
    public Task Rename_EndsWhenAnythingElseIsClicked(string text, bool isRenamed) => OnNav((window, notes) =>
    {
        var renamed = new List<SideNavRename>();
        window.Nav.Renamed += (_, rename) => renamed.Add(rename);
        var nav = Shown.WholeArea(window.Nav);
        Point[] places =
        [
            new(nav.Center.X, Shown.Area(window.Row("設定")).Top - 30), new(window.Width - 5, 5), Shown.Area(window.Row("資料夾")).TopLeft + new Point(4, 4), Shown.Area(window.Row("封存")).Center,
        ];
        foreach (var place in places)
        {
            window.Nav.Rename(notes.Folders);
            window.UpdateLayout();
            InputOf(window).Text = text;
            window.MouseDown(place, MouseButton.Left);
            window.MouseUp(place, MouseButton.Left);

            Assert.Empty(window.GetVisualDescendants().OfType<TextBox>());
            Assert.Equal(isRenamed ? [new SideNavRename(notes.Folders, text)] : [], renamed);
            renamed.Clear();
        }

        // 點到的東西照樣有作用
        Assert.Same(notes.Archive, window.Nav.SelectedItem);
    });

    // 在輸入框裡點是要移動游標
    [Fact]
    public Task Rename_ClickInside_KeepsGoing() => OnNav((window, notes) =>
    {
        window.Nav.Rename(notes.Folders);
        window.UpdateLayout();
        window.Click(InputOf(window));
        Assert.NotNull(InputOf(window));
    });

    // 在輸入框按右鍵是要貼上，不是改好了
    [Fact]
    public Task Rename_StaysOpen_WhileItsMenuIsOpen() => OnNav((window, notes) =>
    {
        window.Nav.Rename(notes.Folders);
        var input = InputOf(window);
        var at = Shown.Area(input).Center;
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();

        Assert.True(input.ContextFlyout is { IsOpen: true });
        Assert.Same(input, InputOf(window));
        input.ContextFlyout!.Hide();
        Dispatcher.UIThread.RunJobs();
        Assert.Same(input, window.Focused);
    });

    // 在小視窗裡改的時候也一樣，小視窗不能關掉，也不能跳出群組的選單
    [Fact]
    public Task Rename_WhenCollapsed_StaysOpen_WhileItsMenuIsOpen() => OnCollapsed((window, notes) =>
    {
        var requests = new List<SideNavMenuRequest>();
        window.Nav.MenuRequested += (_, request) => requests.Add(request);
        window.Nav.Rename(notes.Folders);
        window.UpdateLayout();
        var input = InputOf(window);
        foreach (var x in new[] { 0.1, 0.5, 0.9 })
        {
            // 畫出來之後才知道滑鼠按到的是哪一個
            _ = Picture.Of(window);
            var area = Shown.Area(input);
            var at = new Point(area.Left + area.Width * x, area.Center.Y);
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            Dispatcher.UIThread.RunJobs();

            Assert.Empty(requests);
            Assert.True(input.ContextFlyout is { IsOpen: true });
            Assert.Same(input, InputOf(window));
            Assert.NotNull(window.Flyout);
            input.ContextFlyout!.Hide();
            Dispatcher.UIThread.RunJobs();
        }
    });

    // 看不到畫面的人也要知道這是群組、裡面有幾個、有沒有展開
    [Fact]
    public Task Group_TellsScreenReaders_WhatItIs() => OnNav((window, notes) =>
    {
        string? Help() => Avalonia.Automation.AutomationProperties.GetHelpText(window.Row("資料夾"));
        var count = notes.Folders.Children.Count;
        Assert.Equal($"群組，{count} 項，已展開", Help());
        notes.Folders.IsExpanded = false;
        window.UpdateLayout();
        Assert.Equal($"群組，{count} 項，已收合", Help());
        notes.Folders.Children.RemoveAt(0);
        window.UpdateLayout();
        Assert.Equal($"群組，{count - 1} 項，已收合", Help());
    });

    // 收合時在小視窗裡改，左側欄不會跟著展開
    [Fact]
    public Task Rename_WhenCollapsed_HappensInTheFlyout() => OnCollapsed((window, notes) =>
    {
        var renamed = new List<SideNavRename>();
        window.Nav.Renamed += (_, rename) => renamed.Add(rename);

        window.Nav.Rename(notes.Folders);
        Assert.True(window.Nav.IsCollapsed);
        Assert.True(Shown.Area(window.Flyout!).Contains(Shown.Area(InputOf(window))));
        window.KeyTextInput("專案");
        window.Press(PhysicalKey.Enter);

        Assert.Equal([new SideNavRename(notes.Folders, "專案")], renamed);
        Assert.NotNull(window.Flyout);
    });

    [Fact]
    public Task Menu_ComesFromTheRightButton_AndTheKeyboard() => OnCollapsed((window, notes) =>
    {
        var requests = new List<SideNavMenuRequest>();
        window.Nav.MenuRequested += (_, request) => requests.Add(request);

        RightClick(window, window.Row("封存"));
        window.Click(window.Row("資料夾"));
        var inside = window.FlyoutRow("工作");
        RightClick(window, inside);
        inside.Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.ContextMenu);

        Assert.Equal([(notes.Archive, true), (notes.Work, true), (notes.Work, false)], requests.Select(r => (r.Item, r.AtPointer)));
        Assert.Same(inside, requests[1].Row);

        // 打開選單時小視窗還在
        Assert.NotNull(window.Flyout);
    });

    private static void RightClick(NavWindow window, Control control)
    {
        var at = Shown.Area(control).Center;
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        window.UpdateLayout();
    }

    private static TextBox InputOf(NavWindow window) => Assert.Single(window.GetVisualDescendants().OfType<TextBox>());

    // 中間那一塊，由上到下
    private static string Order(NavWindow window) => string.Join(" ", window.Rows().Skip(1).SkipLast(1).OrderBy(r => Shown.Area(r).Top).Select(r => NavWindow.TextOf(r).Text));

    private static Point At(NavWindow window, string row, double part)
    {
        var area = Shown.Area(window.Row(row));
        return new Point(area.Center.X, area.Top + (area.Height * part));
    }

    private static Task OnDrops(Action<NavWindow, Notes, List<SideNavDrop>> test, bool canCollapse = false) => HeadlessApp.Run(() =>
    {
        var notes = new Notes();
        using var window = new NavWindow(notes.Items, notes.All, canCollapse: canCollapse);
        var drops = new List<SideNavDrop>();
        window.Nav.Dropped += (_, drop) => drops.Add(drop);
        test(window, notes, drops);
    });
}
