using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Animation;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MyApp;

namespace DeskKit.UI.Tests;

public sealed partial class SideNavTests
{
    private const string LongName = "很長的資料夾名稱，長到一行放不下，結尾會被截掉";

    [Fact]
    public Task Click_SelectsTheRow() => OnNav((window, notes) =>
    {
        window.Click(window.Row("封存"));

        Assert.Same(notes.Archive, window.Nav.SelectedItem);
        Assert.Equal(["封存"], window.Rows().Where(r => r.IsChecked == true).Select(r => NavWindow.TextOf(r).Text));
    });

    [Fact]
    public Task ItemInvoked_ComesForClicks_EvenOnTheSelectedRow() => OnNav((window, notes) =>
    {
        var invoked = new List<string>();
        var changes = 0;
        window.Nav.ItemInvoked += (_, item) => invoked.Add(item.Text);
        window.Nav.PropertyChanged += (_, e) =>
        {
            if (e.Property == SideNav.SelectedItemProperty) changes++;
        };

        window.Click(window.Row("全部筆記"));
        window.Click(window.Row("封存"));

        Assert.Equal(["全部筆記", "封存"], invoked);
        Assert.Equal(1, changes);
    });

    [Fact]
    public Task ItemInvoked_ComesForEnterAndSpace_ButNotForArrows() => OnNav((window, notes) =>
    {
        var invoked = new List<string>();
        window.Nav.ItemInvoked += (_, item) => invoked.Add(item.Text);

        window.Row("全部筆記").Focus(NavigationMethod.Tab);
        window.Press(PhysicalKey.ArrowDown);
        window.Press(PhysicalKey.Enter);
        window.Press(PhysicalKey.Space);

        Assert.Same(notes.Folders, window.Nav.SelectedItem);
        Assert.Equal(["資料夾", "資料夾"], invoked);
    });

    [Fact]
    public Task Arrow_CollapsesAndExpands_WithoutChangingTheSelection() => OnNav((window, notes) =>
    {
        window.Nav.SelectedItem = notes.Archive;

        window.Click(window.Arrow("資料夾"));
        Assert.False(notes.Folders.IsExpanded);
        Assert.False(window.IsShown("工作"));
        Assert.Same(notes.Archive, window.Nav.SelectedItem);

        window.Click(window.Arrow("資料夾"));
        Assert.True(notes.Folders.IsExpanded);
        Assert.True(window.IsShown("工作"));
        Assert.Same(notes.Archive, window.Nav.SelectedItem);
    });

    [Fact]
    public Task Arrow_TurnsDown_WhenExpanded() => OnNav((window, notes) =>
    {
        var arrow = (Path)((Border)window.Arrow("資料夾")).Child!;
        Assert.Equal(90, Angle(arrow));

        notes.Folders.IsExpanded = false;
        window.UpdateLayout();
        Assert.Equal(0, Angle(arrow));

        // 沒有動畫時直接轉好，有動畫時才有轉場
        Assert.Null(arrow.Transitions);
        window.Look.Motion = true;
        Assert.Contains(arrow.Transitions!, t => t is TransformOperationsTransition { Duration.TotalMilliseconds: 167 });

        static double Angle(Path arrow) => Math.Round(Math.Atan2(arrow.RenderTransform!.Value.M12, arrow.RenderTransform.Value.M11) * 180 / Math.PI);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Children_FadeIn_OnlyWithMotion(bool motion) => OnNav((window, notes) =>
    {
        window.Look.Motion = motion;
        notes.Folders.IsExpanded = false;
        window.UpdateLayout();

        notes.Folders.IsExpanded = true;
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(motion, SlotOf(window.Row("工作")).Opacity < 1);
        Assert.Equal(1, window.Row("全部筆記").Opacity);
        HeadlessApp.PlayAnimationsUntil(() => SlotOf(window.Row("工作")).Opacity == 1);
    });

    // 換到別的列時，左邊的直條從原本那一列滑過去，看得出是從哪裡換到哪裡
    [Theory]
    [InlineData("全部筆記", "封存")]
    [InlineData("封存", "全部筆記")]
    [InlineData("生活", "工作")]
    public Task Indicator_SlidesFromTheOldRow(string from, string to) => OnNav((window, notes) =>
    {
        window.Click(window.Row(from));
        window.Look.Motion = true;
        var distance = TopOf(window, from) - TopOf(window, to);
        var shifts = RecordShifts(IndicatorOf(window.Row(to)));

        window.Click(window.Row(to));

        HeadlessApp.PlayAnimationsUntil(() => shifts.Count > 0 && shifts[^1] == 0);
        Assert.Equal(distance, shifts[0], 0.5);
        Assert.All(shifts, s => Assert.InRange(s, Math.Min(0, distance), Math.Max(0, distance)));
        Assert.Equal(1, IndicatorOf(window.Row(to)).Opacity);
    });

    [Fact]
    public Task Indicator_DoesNotSlide_WithoutMotion() => OnNav((window, notes) =>
    {
        var shifts = RecordShifts(IndicatorOf(window.Row("封存")));

        window.Click(window.Row("封存"));
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        Assert.Empty(shifts);
    });

    private static Control SlotOf(RadioButton row) => (Control)row.GetVisualParent()!.GetVisualParent()!;

    private static Border IndicatorOf(RadioButton row) => row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Indicator");

    private static double TopOf(NavWindow window, string row) => window.Row(row).TranslatePoint(default, window)!.Value.Y;

    private static double ShiftOf(Visual visual) => (visual.RenderTransform as TranslateTransform)?.Y ?? 0;

    // 動畫照真的時間走，記下每一格，第一格一定是起點
    private static List<double> RecordShifts(Visual visual)
    {
        var transform = (TranslateTransform)(visual.RenderTransform ??= new TranslateTransform());
        var shifts = new List<double>();
        transform.PropertyChanged += (_, e) =>
        {
            if (e.Property == TranslateTransform.YProperty) shifts.Add(transform.Y);
        };
        return shifts;
    }

    // 收合只是看不到，右邊還是原本那一頁，所以選到的不變，由群組顯示
    [Fact]
    public Task SelectedRowInAClosedGroup_IsShownByTheGroup() => OnNav((window, notes) =>
    {
        window.Click(window.Row("工作"));

        window.Click(window.Arrow("資料夾"));

        Assert.Same(notes.Work, window.Nav.SelectedItem);
        Assert.True(window.Row("資料夾").IsChecked);

        notes.Folders.IsExpanded = true;
        Assert.True(window.Row("工作").IsChecked);
        Assert.False(window.Row("資料夾").IsChecked);
    });

    // 程式自己決定改選哪一列，選單不會先跳到別的地方
    [Fact]
    public Task RemovedRow_KeepsTheSelection() => OnNav((window, notes) =>
    {
        window.Nav.SelectedItem = notes.Archive;

        notes.Items.Remove(notes.Archive);

        Assert.Same(notes.Archive, window.Nav.SelectedItem);
        Assert.DoesNotContain(window.Rows(), r => r.IsChecked == true);
        Assert.False(window.IsShown("封存"));
    });

    [Fact]
    public Task Tab_StopsOnTheSelectedRow() => OnNav((window, notes) =>
    {
        window.Nav.SelectedItem = notes.Life;

        window.Press(PhysicalKey.Tab);
        Assert.Same(window.Row("生活"), window.Focused);

        window.Press(PhysicalKey.Tab);
        Assert.Same(window.Other, window.Focused);

        window.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Same(window.Row("生活"), window.Focused);
    });

    [Fact]
    public Task UpAndDown_MoveThroughVisibleRows() => OnNav((window, notes) =>
    {
        window.Press(PhysicalKey.Tab);

        window.Press(PhysicalKey.ArrowDown);
        ExpectFocusedAndSelected(window, notes.Folders, "資料夾");
        window.Press(PhysicalKey.ArrowDown);
        ExpectFocusedAndSelected(window, notes.Work, "工作");
        window.Press(PhysicalKey.ArrowDown);
        ExpectFocusedAndSelected(window, notes.Life, "生活");
        window.Press(PhysicalKey.ArrowDown);
        ExpectFocusedAndSelected(window, notes.Archive, "封存");
        window.Press(PhysicalKey.ArrowDown);
        ExpectFocusedAndSelected(window, notes.Settings, "設定");
        window.Press(PhysicalKey.ArrowUp);
        window.Press(PhysicalKey.ArrowUp);
        ExpectFocusedAndSelected(window, notes.Life, "生活");
        window.Press(PhysicalKey.ArrowUp);
        window.Press(PhysicalKey.ArrowUp);
        ExpectFocusedAndSelected(window, notes.Folders, "資料夾");

        notes.Folders.IsExpanded = false;
        window.Press(PhysicalKey.ArrowDown);
        ExpectFocusedAndSelected(window, notes.Archive, "封存");
        window.Press(PhysicalKey.ArrowUp);
        ExpectFocusedAndSelected(window, notes.Folders, "資料夾");
    });

    [Fact]
    public Task HomeAndEnd_GoToTheEnds() => OnNav((window, notes) =>
    {
        window.Nav.SelectedItem = notes.Life;
        window.Press(PhysicalKey.Tab);

        window.Press(PhysicalKey.End);
        ExpectFocusedAndSelected(window, notes.Settings, "設定");

        window.Press(PhysicalKey.Home);
        ExpectFocusedAndSelected(window, notes.All, "全部筆記");
    });

    [Fact]
    public Task LeftAndRight_CollapseExpandAndGoToTheParent() => OnNav((window, notes) =>
    {
        window.Nav.SelectedItem = notes.Work;
        window.Press(PhysicalKey.Tab);

        window.Press(PhysicalKey.ArrowLeft);
        ExpectFocusedAndSelected(window, notes.Folders, "資料夾");
        Assert.True(notes.Folders.IsExpanded);

        window.Press(PhysicalKey.ArrowLeft);
        ExpectFocusedAndSelected(window, notes.Folders, "資料夾");
        Assert.False(notes.Folders.IsExpanded);
        Assert.False(window.IsShown("工作"));

        window.Press(PhysicalKey.ArrowRight);
        ExpectFocusedAndSelected(window, notes.Folders, "資料夾");
        Assert.True(notes.Folders.IsExpanded);
        Assert.True(window.IsShown("工作"));

        // 不是群組的列，左右鍵什麼都不做
        window.Press(PhysicalKey.End);
        window.Press(PhysicalKey.ArrowLeft);
        window.Press(PhysicalKey.ArrowRight);
        ExpectFocusedAndSelected(window, notes.Settings, "設定");
        Assert.True(notes.Folders.IsExpanded);
    });

    [Theory]
    [InlineData(-1, null)]
    [InlineData(0, null)]
    [InlineData(5, "5")]
    [InlineData(999, "999")]
    [InlineData(1000, "999+")]
    public void CountText_FollowsTheRules(int count, string? expected) =>
        Assert.Equal(expected, new SideNavItem("work", "工作") { Count = count }.CountText);

    // 選單裡最重要的那個數字用主題色底，其他是灰底
    [Fact]
    public Task Count_SitsInARoundLabel() => OnNav((window, notes) =>
    {
        notes.Items.Insert(0, new SideNavItem("inbox", "收件夾") { Count = 128, HighlightsCount = true, Area = SideNavArea.Top });
        foreach (var look in Looks.All)
        {
            window.Look.Apply(look);
            window.UpdateLayout();
            Expect("收件夾", "128", "DeskKitAccentBrush", "DeskKitBackgroundBrush");
            Expect("工作", "3", "DeskKitLineBrush", "DeskKitSubtleBrush");

            // 沒有數字的列不留標籤的位置
            Assert.DoesNotContain(window.Row("生活").GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("count") && Shown.IsOnScreen(b));
        }

        void Expect(string row, string number, string background, string foreground)
        {
            var label = Assert.Single(window.Row(row).GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("count"));
            // 主題色底的數字是粗體，要用 EvenTextBlock 每一筆才一樣粗
            var text = Assert.IsType<EvenTextBlock>(label.Child);
            Assert.Equal(number, text.Text);
            Assert.Same(window.FindResource(background), label.Background);
            Assert.Same(window.FindResource(foreground), text.Foreground);

            // 一位數的標籤也是圓的，不會變成直的
            Assert.Equal(label.Bounds.Height / 2, label.CornerRadius.TopLeft);
            Assert.True(label.Bounds.Width >= label.Bounds.Height, $"「{row}」的標籤是 {label.Bounds.Size}。");
            Assert.Equal(Shown.WholeArea(label).Center.X, Shown.WholeArea(text).Center.X, 0.5);
            Assert.True(Shown.WholeArea(label).Contains(Shown.WholeArea(text)), $"「{row}」的數字超出標籤。");
        }
    });

    [Fact]
    public Task Changes_ShowRightAway() => OnNav((window, notes) =>
    {
        var icon = Geometry.Parse("M3 4h18v4H3z");

        notes.Work.Text = "專案";
        notes.Work.Count = 1000;
        notes.Archive.Icon = icon;
        notes.Folders.Children.Add(new SideNavItem("travel", "旅行"));

        Assert.False(window.IsShown("工作"));
        Assert.True(window.IsShown("專案"));
        Assert.True(window.IsShown("999+"));
        Assert.True(window.IsShown("旅行"));
        Assert.Contains(window.Row("封存").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible && p.Data == icon);
    });

    // 上、中、下三塊之間各一條線，群組後面接著不在群組裡的列也有一條，才不會看起來像同一組
    [Fact]
    public Task Lines_SeparateTheAreasAndTheUngroupedRows() => OnNav((window, notes) =>
    {
        ExpectLines(("全部筆記", "資料夾"), ("生活", "封存"), ("封存", "設定"));

        notes.Items.Move(notes.Items.IndexOf(notes.Archive), 1);
        ExpectLines(("全部筆記", "封存"), ("生活", "設定"));

        notes.Items.Remove(notes.Settings);
        ExpectLines(("全部筆記", "封存"));

        void ExpectLines(params (string Above, string Below)[] expected)
        {
            window.UpdateLayout();
            var lines = window.Nav.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("line") && Shown.IsOnScreen(b)).Select(Shown.Area).OrderBy(a => a.Top).ToList();
            Assert.Equal(expected.Length, lines.Count);
            foreach (var (line, (above, below)) in lines.Zip(expected))
            {
                Assert.True(line.Top >= Shown.Area(window.Row(above)).Bottom, $"線在「{above}」上面：{line}");
                Assert.True(line.Bottom <= Shown.Area(window.Row(below)).Top, $"線在「{below}」下面：{line}");
            }
        }
    });

    [Fact]
    public Task RowsInAGroup_AreNotIndented() => OnNav((window, notes) =>
    {
        notes.Work.Icon = Geometry.Parse("M4 7h16v12H4z");
        notes.Archive.Icon = Geometry.Parse("M3 4h18v4H3z");

        var text = Left(NavWindow.TextOf(window.Row("全部筆記")));
        Assert.Equal(text, Left(NavWindow.TextOf(window.Row("工作"))), 0.5);
        Assert.Equal(text, Left(NavWindow.TextOf(window.Row("生活"))), 0.5);
        Assert.Equal(text, Left(NavWindow.TextOf(window.Row("封存"))), 0.5);

        static double Left(Visual visual) => Shown.WholeArea(visual).Left;
    });

    // 展開時底下各列已經有數字了
    [Fact]
    public Task GroupCount_ShowsOnlyWhenClosed() => OnNav((window, notes) =>
    {
        notes.Folders.Count = 7;
        Assert.False(window.IsShown("7"));

        notes.Folders.IsExpanded = false;
        Assert.True(window.IsShown("7"));
    });

    // 放不下時只捲動中間，上面和下面的一直看得到
    [Fact]
    public Task OnlyTheMiddleScrolls() => HeadlessApp.Run(() =>
    {
        var items = new ObservableCollection<SideNavItem>(Enumerable.Range(1, 30).Select(i => new SideNavItem($"{i}", $"第 {i} 本")));
        items.Insert(0, new SideNavItem("all", "全部") { Area = SideNavArea.Top });
        items.Add(new SideNavItem("settings", "設定") { Area = SideNavArea.Bottom });
        using var window = new NavWindow(items, items[0], height: 300);

        window.Nav.SelectedItem = items[30];
        window.Row("第 30 本").BringIntoView();
        window.UpdateLayout();

        Assert.True(Shown.IsOnScreen(window.Row("第 30 本")));
        Assert.True(Shown.IsOnScreen(window.Row("全部")));
        Assert.True(Shown.IsOnScreen(window.Row("設定")));
        Assert.False(Shown.IsOnScreen(window.Row("第 1 本")));
    });

    // 收合群組時，底下的列從原本的地方往上滑
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ClosingAGroup_SlidesTheRowsBelow(bool motion) => OnNav((window, notes) =>
    {
        var old = TopOf(window, "封存");
        window.Look.Motion = motion;
        var shifts = RecordShifts(SlotOf(window.Row("封存")));

        notes.Folders.IsExpanded = false;

        Dispatcher.UIThread.RunJobs();
        if (!motion)
        {
            Assert.Empty(shifts);
            return;
        }

        HeadlessApp.PlayAnimationsUntil(() => shifts.Count > 1 && shifts[^1] == 0);
        Assert.Equal(old - TopOf(window, "封存"), shifts.Max(), 1);
        Assert.All(shifts, s => Assert.True(s >= 0));
    });

    // macOS 的中文字型行高比較大，程式也可能自己把字放大。群組的標題比別的列矮，最容易被切掉
    [Theory]
    [InlineData(1, 28)]
    [InlineData(2, 0)]
    public Task GroupTitle_IsNotCutOff_WhenTheTextIsBigger(double textSize, double height) => OnNav((window, notes) =>
    {
        var row = window.Row("資料夾");
        var text = NavWindow.TextOf(row);
        text.FontSize *= textSize;
        window.UpdateLayout();

        Assert.True(text.Bounds.Height >= text.TextLayout.Height - 0.5, $"需要高度 {text.TextLayout.Height}，只有 {text.Bounds.Height}。");
        if (height > 0) Assert.Equal(height, row.Bounds.Height);
    });

    // 整個 24x24 的格子一起縮成 20x20、對準 16x16 那一格的中間，不是把每個圖示各自撐滿：窄的插頭還在中間，比圓圈小
    [Fact]
    public Task Icon_KeepsItsPlaceInThe24Grid() => OnNav((window, notes) =>
    {
        notes.All.Icon = Geometry.Parse("M9 3v4 M15 3v4 M7 7h10v4a5 5 0 0 1-10 0z M12 16v5");
        notes.Archive.Icon = Geometry.Parse("M12 3.5a8.5 8.5 0 1 0 0 17a8.5 8.5 0 1 0 0-17z");
        window.UpdateLayout();

        var plug = Drawn(window.Row("全部筆記"));
        var circle = Drawn(window.Row("封存"));
        Assert.Equal(circle.Center.X, plug.Center.X, 0.5);
        Assert.Equal(10 * 20 / 24.0, plug.Width, 0.5);
        Assert.Equal(17 * 20 / 24.0, circle.Width, 0.5);

        // 格子的中心就是 16x16 那一格的中心
        var box = Box(window.Row("封存"));
        Assert.Equal(box.Center.X, circle.Center.X, 0.5);
        Assert.Equal(box.Center.Y, circle.Center.Y, 0.5);

        Path IconOf(RadioButton row) => Assert.Single(row.GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible && p.Classes.Contains("icon"));

        Rect Drawn(RadioButton row)
        {
            var icon = IconOf(row);
            return icon.RenderedGeometry!.Bounds.TransformToAABB(icon.TransformToVisual(window)!.Value);
        }

        Rect Box(RadioButton row)
        {
            var icon = IconOf(row);
            return new Rect(((Visual)icon.GetVisualParent()!).TranslatePoint(icon.Bounds.Position, window)!.Value, icon.Bounds.Size);
        }
    });

    [Fact]
    public Task AutomationName_HasTextAndCount() => OnNav((window, notes) =>
    {
        Assert.Equal("工作 3", NameOf(window.Row("工作")));
        Assert.Equal("生活", NameOf(window.Row("生活")));

        notes.Work.Count = 1000;
        Assert.Equal("工作 999+", NameOf(window.Row("工作")));

        static string? NameOf(Control row) => ControlAutomationPeer.CreatePeerForElement(row).GetName();
    });

    [Fact]
    public Task LongText_IsTrimmed_AndShowsTheFullTextOnHover() => HeadlessApp.RunAsync(async () =>
    {
        var notes = new Notes();
        notes.Life.Text = LongName;
        using var window = new NavWindow(notes.Items, notes.All);

        var row = window.Row(LongName);
        Assert.True(NavWindow.TextOf(row).TextLayout.TextLines.Single().HasCollapsed, "太長的文字沒有被截掉。");

        window.MouseMove(Shown.Area(row).Center);
        await HeadlessApp.Until(() => ToolTip.GetIsOpen(row));
        Assert.Equal(LongName, ToolTip.GetTip(row));
    });

    [Fact]
    public Task ShortText_HasNoTooltip() => HeadlessApp.Run(() =>
    {
        var notes = new Notes();
        notes.Life.Text = LongName;
        using var window = new NavWindow(notes.Items, notes.All);
        Assert.NotNull(ToolTip.GetTip(window.Row(LongName)));

        notes.Life.Text = "生活";

        Assert.All(window.Rows(), row => Assert.Null(ToolTip.GetTip(row)));
    });

    [Fact]
    public Task ManyRows_CanBeScrolled() => HeadlessApp.Run(() =>
    {
        var books = new ObservableCollection<SideNavItem>(Enumerable.Range(1, 30).Select(i => new SideNavItem($"{i}", $"第 {i} 本")));
        using var window = new NavWindow(books, books[0], height: 300);
        Assert.False(Shown.IsOnScreen(window.Row("第 30 本")));

        window.Press(PhysicalKey.Tab);
        window.Press(PhysicalKey.End);

        var last = Shown.Area(window.Row("第 30 本"));
        Assert.Equal(Shown.WholeArea(window.Row("第 30 本")).Height, last.Height, 0.5);
    });

    [Fact]
    public Task ToggleChip_LooksLikeRadioChip() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All)
        {
            gallery.Look.Apply(look);
            gallery.UpdateLayout();
            Assert.True(gallery.ToggleChip.IsChecked);
            Assert.Same(gallery.FindResource("DeskKitAccentBackgroundBrush"), gallery.ToggleChip.Background);
            Assert.Same(gallery.FindResource("DeskKitAccentBrush"), gallery.ToggleChip.Foreground);
        }

        var center = Shown.Area(gallery.ToggleChip).Center;
        gallery.MouseDown(center, MouseButton.Left);
        gallery.MouseUp(center, MouseButton.Left);
        gallery.MouseMove(new Point(1, 1));

        Assert.False(gallery.ToggleChip.IsChecked);
        Assert.Same(gallery.Chip.Background, gallery.ToggleChip.Background);
        Assert.Same(gallery.Chip.Foreground, gallery.ToggleChip.Foreground);
    });

    // README 的範例：SelectedItem 不用指定就是雙向綁定
    [Fact]
    public Task ReadmeExample_FollowsTheSelectionBothWays() => HeadlessApp.Run(() =>
    {
        var menu = new NotesMenu();
        using var window = new NavWindow([]);
        window.Nav.DataContext = menu;
        window.Nav.Bind(SideNav.ItemsProperty, CompiledBinding.Create((NotesMenu m) => m.Items));
        window.Nav.Bind(SideNav.SelectedItemProperty, CompiledBinding.Create((NotesMenu m) => m.Selected));
        Assert.True(window.Row("全部筆記").IsChecked);

        window.Click(window.Row("封存"));
        Assert.Equal("archive", menu.Selected?.Key);

        menu.Selected = menu.Folders.Children[1];
        Assert.True(window.Row("生活").IsChecked);

        menu.ShowCounts(new Dictionary<string, int> { ["work"] = 3 });
        Assert.True(window.IsShown("3"));
        Assert.Equal("全部筆記 3", ControlAutomationPeer.CreatePeerForElement(window.Row("全部筆記")).GetName());
    });

    private static void ExpectFocusedAndSelected(NavWindow window, SideNavItem item, string text)
    {
        var row = window.Row(text);
        Assert.Same(item, window.Nav.SelectedItem);
        Assert.True(row.IsChecked, $"「{text}」沒有選起來。");
        Assert.Same(row, window.Focused);
        Assert.True(row.Classes.Contains(":focus-visible"), $"「{text}」沒有焦點外框。");
    }

    private static Task OnNav(Action<NavWindow, Notes> test) => HeadlessApp.Run(() =>
    {
        var notes = new Notes();
        using var window = new NavWindow(notes.Items, notes.All);
        test(window, notes);
    });

    /// <summary>筆記程式的選單：上面是全部筆記，中間是資料夾群組（工作和生活）和封存，下面是設定。</summary>
    private sealed class Notes
    {
        public Notes()
        {
            Folders = new SideNavItem("folders", "資料夾") { IsGroup = true, CanDrag = true, Children = { Work, Life } };
            Items = [All, Folders, Archive, Settings];
        }

        public SideNavItem All { get; } = new("all", "全部筆記") { Count = 12, Area = SideNavArea.Top };

        public SideNavItem Work { get; } = new("work", "工作") { Count = 3, CanDrag = true };

        public SideNavItem Life { get; } = new("life", "生活") { CanDrag = true };

        public SideNavItem Folders { get; }

        public SideNavItem Archive { get; } = new("archive", "封存") { CanDrag = true };

        public SideNavItem Settings { get; } = new("settings", "設定") { Area = SideNavArea.Bottom };

        public ObservableCollection<SideNavItem> Items { get; }
    }
}
