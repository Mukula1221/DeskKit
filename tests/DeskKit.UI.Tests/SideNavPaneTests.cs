using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

// 收成只剩圖示、拖右邊改寬度，和收合時的群組小視窗
public sealed partial class SideNavTests
{
    [Fact]
    public Task Toggle_LeavesOnlyTheIcons() => OnPane((window, notes) =>
    {
        Assert.Equal(224, window.Nav.Bounds.Width);
        var icon = IconLeft(window, "全部筆記");
        Assert.Equal(icon + 8, ToggleCenter(window));

        window.Click(ToggleOf(window));

        Assert.True(window.Nav.IsCollapsed);
        Assert.Equal(SideNav.CollapsedWidth, window.Nav.Bounds.Width);
        Assert.Equal(["全部筆記", "資料夾", "封存", "設定"], window.Rows().Select(r => NavWindow.TextOf(r).Text));
        Assert.All(window.Rows(), r => Assert.Equal(0, NavWindow.TextOf(r).Opacity));

        // 圖示和收合的按鈕都在正中間
        Assert.Equal(SideNav.CollapsedWidth / 2, IconLeft(window, "全部筆記") + 8);
        Assert.Equal(SideNav.CollapsedWidth / 2, ToggleCenter(window));

        window.Click(ToggleOf(window));
        Assert.False(window.Nav.IsCollapsed);
        Assert.Equal(224, window.Nav.Bounds.Width);
        Assert.Equal(icon, IconLeft(window, "全部筆記"));
        Assert.True(window.IsShown("工作"));
    });

    // 左邊的直條和圖示中間要看得出有空隙，直條也不能貼著焦點外框
    [Theory]
    [InlineData(false, 23)]
    [InlineData(true, 13)]
    public Task Indicator_HasRoomOnBothSides(bool isCollapsed, double room) => OnPane((window, notes) =>
    {
        window.Nav.IsCollapsed = isCollapsed;
        window.UpdateLayout();
        foreach (var row in window.Rows())
        {
            window.Nav.SelectedItem = (SideNavItem)row.DataContext!;
            window.UpdateLayout();
            Assert.True(IndicatorOf(row).IsVisible);
            var (bar, left) = (Shown.WholeArea(IndicatorOf(row)), Shown.WholeArea(row).Left);
            var icon = Shown.WholeArea(row.GetVisualDescendants().OfType<Panel>().Single(p => p.Classes.Contains("front"))).Left;
            Assert.True(icon - bar.Right >= room, $"「{NavWindow.TextOf(row).Text}」的直條和圖示只差 {icon - bar.Right}。");
            Assert.True(bar.Left - left >= 4, $"「{NavWindow.TextOf(row).Text}」的直條離外框太近。");
        }
    });

    // 看不到文字的時候，名稱和數字在提示裡。群組的數字也要看得到，底下的連線不在畫面上
    [Fact]
    public Task Collapsed_ShowsTheNumberOnTheIcon_AndTheNameInATip() => OnPane((window, notes) =>
    {
        notes.Folders.Count = 7;
        window.Nav.IsCollapsed = true;
        window.UpdateLayout();

        Assert.Equal("全部筆記 12", ToolTip.GetTip(window.Row("全部筆記")));
        Assert.Equal("資料夾 7", ToolTip.GetTip(window.Row("資料夾")));
        Assert.Equal("封存", ToolTip.GetTip(window.Row("封存")));
        Assert.Equal("資料夾 7", ControlAutomationPeer.CreatePeerForElement(window.Row("資料夾")).GetName());

        var badge = Assert.Single(window.Row("資料夾").GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("badge") && Shown.IsOnScreen(b));
        Assert.Equal("7", ((TextBlock)badge.Child!).Text);
        Assert.True(Shown.Area(window.Nav).Contains(Shown.WholeArea(badge)), "數字超出選單。");

        notes.Folders.Count = 1000;
        window.UpdateLayout();
        Assert.Equal("資料夾 999+", ToolTip.GetTip(window.Row("資料夾")));
        Assert.Equal("99+", ((TextBlock)badge.Child!).Text);
        Assert.Equal(Shown.WholeArea(badge), Shown.Area(badge));

        // 在右上角，圖示的中心看得到
        Assert.False(Shown.WholeArea(badge).Contains(Shown.Area(window.Row("資料夾")).Center));
    });

    [Fact]
    public Task Toggle_SlidesTheWidth_OnlyWithMotion() => OnPane((window, notes) =>
    {
        window.Look.Motion = true;
        var (widths, icons) = (new List<double>(), new List<double>());
        window.Nav.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.BoundsProperty) (widths, icons) = ([.. widths, window.Nav.Bounds.Width], [.. icons, IconLeft(window, "全部筆記")]);
        };

        window.Nav.IsCollapsed = true;
        HeadlessApp.PlayAnimationsUntil(() => window.Nav.Bounds.Width == SideNav.CollapsedWidth);
        Assert.Contains(widths, w => w is > 60 and < 215);
        Assert.Equal(widths.OrderDescending(), widths);

        // 圖示跟著滑過去，不會跳一下
        Assert.Contains(icons, x => x is > 25 and < 33);
        Assert.Equal(icons.OrderDescending(), icons);

        // 動到一半又按一次，從現在的寬度往回走
        window.Nav.IsCollapsed = false;
        HeadlessApp.PlayAnimationsUntil(() => window.Nav.Bounds.Width > 80);
        window.Nav.IsCollapsed = true;
        HeadlessApp.PlayAnimationsUntil(() => window.Nav.Bounds.Width == SideNav.CollapsedWidth);
        window.Nav.IsCollapsed = false;
        HeadlessApp.PlayAnimationsUntil(() => window.Nav.Bounds.Width == 224);

        // 文字淡入是另一個動畫，電腦忙的時候會晚幾格
        HeadlessApp.PlayAnimationsUntil(() => NavWindow.TextOf(window.Row("全部筆記")).Opacity == 1);
    });

    [Theory]
    [InlineData(300, 300)]
    [InlineData(150, 180)]
    [InlineData(460, 400)]
    public Task DraggingTheEdge_ChangesTheWidth(double to, double expected) => OnPane((window, notes) =>
    {
        var changes = new List<double>();
        window.Nav.PropertyChanged += (_, e) =>
        {
            if (e.Property == SideNav.PaneWidthProperty) changes.Add(window.Nav.PaneWidth);
        };

        DragEdge(window, to);

        Assert.Equal(expected, window.Nav.Bounds.Width);
        // 放開才算，途中不會一直存檔
        Assert.Equal([expected], changes);
    });

    [Fact]
    public Task DraggingTheEdge_FarEnough_Collapses_AndKeepsTheWidth() => OnPane((window, notes) =>
    {
        window.Nav.PaneWidth = 300;

        DragEdge(window, 100);
        Assert.True(window.Nav.IsCollapsed);
        Assert.Equal(SideNav.CollapsedWidth, window.Nav.Bounds.Width);
        Assert.Equal(300, window.Nav.PaneWidth);

        DragEdge(window, 260);
        Assert.False(window.Nav.IsCollapsed);
        Assert.Equal(260, window.Nav.Bounds.Width);

        var edge = Shown.WholeArea(window.Nav).Right - 2;
        window.MouseDown(new Point(edge, 200), MouseButton.Left);
        window.MouseUp(new Point(edge, 200), MouseButton.Left);
        window.MouseDown(new Point(edge, 200), MouseButton.Left);
        window.MouseUp(new Point(edge, 200), MouseButton.Left);
        window.UpdateLayout();
        Assert.Equal(224, window.Nav.Bounds.Width);
    });

    // 視窗變窄時暫時讓出位置，記住的寬度不變。只點一下邊線也不算改過
    [Fact]
    public Task WidthLimit_OnlyChangesWhatIsShown() => OnPane((window, notes) =>
    {
        window.Nav.PaneWidth = 320;
        window.Nav.WidthLimit = 200;
        window.UpdateLayout();
        Assert.Equal(200, window.Nav.Bounds.Width);

        window.MouseDown(new Point(198, 200), MouseButton.Left);
        window.MouseUp(new Point(198, 200), MouseButton.Left);
        Assert.Equal(320, window.Nav.PaneWidth);

        window.Nav.WidthLimit = 100;
        window.UpdateLayout();
        Assert.Equal(180, window.Nav.Bounds.Width);

        window.Nav.WidthLimit = double.PositiveInfinity;
        window.UpdateLayout();
        Assert.Equal(320, window.Nav.Bounds.Width);
    });

    [Fact]
    public Task Edge_CanBeMovedWithTheKeyboard() => OnPane((window, notes) =>
    {
        window.Press(PhysicalKey.Tab);
        Assert.Same(ToggleOf(window), window.Focused);
        window.Press(PhysicalKey.Tab);
        window.Press(PhysicalKey.Tab);
        window.Press(PhysicalKey.ArrowRight);
        window.Press(PhysicalKey.ArrowRight);
        window.Press(PhysicalKey.ArrowLeft);

        Assert.Equal(240, window.Nav.PaneWidth);
        window.Press(PhysicalKey.Tab);
        Assert.Same(window.Other, window.Focused);
    });

    [Fact]
    public Task CollapsedGroup_OpensItsRowsBesideTheIcon() => OnCollapsed((window, notes) =>
    {
        window.Click(window.Row("資料夾"));

        Assert.Equal(["資料夾", "工作", "生活"], window.FlyoutRows().Select(r => NavWindow.TextOf(r).Text));
        var area = Shown.Area(window.Flyout!);
        Assert.True(area.Left >= window.Nav.Bounds.Right, $"小視窗蓋到選單：{area}");
        Assert.Equal(Shown.Area(window.Row("資料夾")).Top, area.Top, 1);

        // 只是打開，還沒有選
        Assert.Same(notes.All, window.Nav.SelectedItem);
        Assert.False(window.Row("資料夾").IsChecked);

        var invoked = new List<SideNavItem>();
        window.Nav.ItemInvoked += (_, item) => invoked.Add(item);
        window.Click(window.FlyoutRow("生活"));
        Assert.Null(window.Flyout);
        Assert.Same(notes.Life, window.Nav.SelectedItem);
        Assert.Equal([notes.Life], invoked);

        // 左側看不到選到的連線，由群組的圖示顯示
        Assert.True(window.Row("資料夾").IsChecked);

        window.Click(window.Row("資料夾"));
        Assert.True(window.FlyoutRow("生活").IsChecked);
        window.Click(window.FlyoutRow("資料夾"));
        Assert.Same(notes.Folders, window.Nav.SelectedItem);
    });

    [Fact]
    public Task Flyout_ClosesWhenClickedOutside_OrAgain_OrExpanded() => OnCollapsed((window, notes) =>
    {
        window.Click(window.Row("資料夾"));
        window.Click(window.Row("資料夾"));
        Assert.Null(window.Flyout);

        window.Click(window.Row("資料夾"));
        window.Click(window.Other);
        Assert.Null(window.Flyout);

        window.Click(window.Row("資料夾"));
        window.Nav.IsCollapsed = false;
        window.UpdateLayout();
        Assert.Null(window.Flyout);

        window.Nav.IsCollapsed = true;
        window.Click(window.Row("資料夾"));
        window.Width += 50;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.Null(window.Flyout);
        Assert.Empty(window.Nav.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>());
    });

    [Fact]
    public Task Flyout_OnlyOneAtATime() => OnCollapsed((window, notes) =>
    {
        notes.Items.Insert(2, new SideNavItem("more", "更多") { IsGroup = true, Children = { new("trip", "旅行") } });

        window.Click(window.Row("資料夾"));
        window.Click(window.Row("更多"));

        Assert.Equal(["更多", "旅行"], window.FlyoutRows().Select(r => NavWindow.TextOf(r).Text));
    });

    // 開著的時候來了新通知、連線被移走
    [Fact]
    public Task Flyout_FollowsTheGroup() => OnCollapsed((window, notes) =>
    {
        window.Click(window.Row("資料夾"));

        notes.Work.Count = 8;
        notes.Folders.Children.Remove(notes.Life);
        notes.Folders.Children.Add(new SideNavItem("trip", "旅行"));
        Assert.Equal(["資料夾", "工作", "旅行"], window.FlyoutRows().Select(r => NavWindow.TextOf(r).Text));
        Assert.Contains(window.FlyoutRow("工作").GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "8" && Shown.IsOnScreen(t));

        notes.Folders.Children.Clear();
        window.UpdateLayout();
        Assert.Null(window.Flyout);

        notes.Folders.Children.Add(notes.Life);
        window.Click(window.Row("資料夾"));
        notes.Items.Remove(notes.Folders);
        window.UpdateLayout();
        Assert.Null(window.Flyout);
    });

    [Fact]
    public Task Flyout_WithTheKeyboard() => OnCollapsed((window, notes) =>
    {
        window.Press(PhysicalKey.Tab);
        window.Press(PhysicalKey.Tab);

        // 走到群組只是選到它，不會自己打開
        window.Press(PhysicalKey.ArrowDown);
        ExpectFocusedAndSelected(window, notes.Folders, "資料夾");
        Assert.Null(window.Flyout);

        window.Press(PhysicalKey.ArrowRight);
        Assert.Same(window.FlyoutRow("工作"), window.Focused);
        window.Press(PhysicalKey.ArrowDown);
        window.Press(PhysicalKey.ArrowDown);
        Assert.Same(window.FlyoutRow("生活"), window.Focused);
        window.Press(PhysicalKey.Home);
        Assert.Same(window.FlyoutRow("資料夾"), window.Focused);

        window.Press(PhysicalKey.Escape);
        Assert.Null(window.Flyout);
        Assert.Same(window.Row("資料夾"), window.Focused);

        window.Press(PhysicalKey.Enter);
        window.Press(PhysicalKey.ArrowLeft);
        Assert.Null(window.Flyout);

        window.Press(PhysicalKey.Space);
        window.Press(PhysicalKey.Enter);
        Assert.Null(window.Flyout);
        Assert.Same(notes.Work, window.Nav.SelectedItem);
        Assert.Same(window.Row("資料夾"), window.Focused);
    });

    [Fact]
    public Task Flyout_SlidesIn_AndFadesOut() => OnCollapsed((window, notes) =>
    {
        window.Look.Motion = true;
        window.Click(window.Row("資料夾"));
        var card = window.Flyout!;
        HeadlessApp.PlayAnimationsUntil(() => card.Opacity < 1 && ((TranslateTransform)card.RenderTransform!).X < 0);
        HeadlessApp.PlayAnimationsUntil(() => card.Opacity == 1 && ((TranslateTransform)card.RenderTransform!).X == 0);

        window.Click(window.Row("資料夾"));
        Assert.Null(window.Flyout);
        HeadlessApp.PlayAnimationsUntil(() => card.Opacity is > 0 and < 1);
        HeadlessApp.PlayAnimationsUntil(() => !card.IsAttachedToVisualTree());
    });

    // 用滑鼠點開的，焦點還在圖示上
    [Fact]
    public Task Flyout_OpenedByMouse_FollowsTheKeyboardToo() => OnCollapsed((window, notes) =>
    {
        window.Click(window.Row("資料夾"));
        Assert.Same(window.Row("資料夾"), window.Focused);
        window.Press(PhysicalKey.Escape);
        Assert.Null(window.Flyout);
        Assert.Same(window.Row("資料夾"), window.Focused);

        // 右鍵走進已經打開的那一個，不會重開
        window.Click(window.Row("資料夾"));
        var flyout = window.Flyout;
        window.Press(PhysicalKey.ArrowRight);
        Assert.Same(flyout, window.Flyout);
        Assert.Same(window.FlyoutRow("工作"), window.Focused);
        window.Press(PhysicalKey.Escape);

        // 走到別列就關掉
        window.Click(window.Row("資料夾"));
        window.Press(PhysicalKey.ArrowUp);
        Assert.Null(window.Flyout);
        ExpectFocusedAndSelected(window, notes.All, "全部筆記");
    });

    // 很多組連線時不超出視窗，裡面可以捲動
    [Fact]
    public Task Flyout_FitsInTheWindow() => OnCollapsed((window, notes) =>
    {
        for (var i = 0; i < 30; i++) notes.Folders.Children.Add(new SideNavItem($"b{i}", $"第 {i} 本"));

        window.Click(window.Row("資料夾"));

        var area = Shown.WholeArea(window.Flyout!);
        Assert.True(area.Top >= 0 && area.Bottom <= window.ClientSize.Height, $"小視窗 {area} 超出視窗 {window.ClientSize}");
        window.Press(PhysicalKey.Escape);
        window.Row("資料夾").Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.ArrowRight);
        window.Press(PhysicalKey.End);
        Assert.True(Shown.IsOnScreen(window.FlyoutRow("第 29 本")));
    });

    [Fact]
    public Task Collapsed_LooksRight_InEveryStyle() => OnCollapsed((window, notes) =>
    {
        window.Click(window.Row("資料夾"));
        foreach (var look in Looks.All)
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            Assert.Same(window.FindResource("DeskKitCardBrush"), window.Flyout!.Background);
            Assert.Equal(FontWeight.SemiBold, NavWindow.TextOf(window.FlyoutRow("資料夾")).FontWeight);
            Assert.All(window.FlyoutRows(), r => Assert.Equal(1, NavWindow.TextOf(r).Opacity));
        }
    });

    private static Button ToggleOf(NavWindow window) => Assert.Single(window.Nav.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("toggle"));

    private static double ToggleCenter(NavWindow window) =>
        ToggleOf(window).GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single().TranslatePoint(new Point(8, 0), window.Nav)!.Value.X;

    private static double IconLeft(NavWindow window, string row) =>
        window.Row(row).GetVisualDescendants().OfType<Panel>().Single(p => p.Classes.Contains("front")).TranslatePoint(default, window.Nav)!.Value.X;

    private static void DragEdge(NavWindow window, double to)
    {
        window.UpdateLayout();

        // 按在邊線裡面 2 的地方，拖完右邊要剛好在 to
        window.MouseDown(new Point(window.Nav.Bounds.Width - 2, 200), MouseButton.Left);
        window.MouseMove(new Point((window.Nav.Bounds.Width + to) / 2, 200));
        window.MouseMove(new Point(to - 2, 200));
        window.MouseUp(new Point(to - 2, 200), MouseButton.Left);
        window.UpdateLayout();
    }

    private static Task OnPane(Action<NavWindow, Notes> test) => HeadlessApp.Run(() =>
    {
        var notes = new Notes();
        using var window = new NavWindow(notes.Items, notes.All, canCollapse: true);
        window.Width = 700;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        test(window, notes);
    });

    private static Task OnCollapsed(Action<NavWindow, Notes> test) => OnPane((window, notes) =>
    {
        window.Nav.IsCollapsed = true;
        window.UpdateLayout();
        test(window, notes);
    });
}
