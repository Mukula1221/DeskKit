using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskKit.UI.Look;
using Microsoft.Extensions.Time.Testing;

namespace DeskKit.UI.Tests;

public sealed class MessageBarTests
{
    private static readonly TimeSpan Almost = TimeSpan.FromSeconds(4.9);
    private static readonly TimeSpan Rest = TimeSpan.FromSeconds(0.1);

    [Fact]
    public Task Show_ShowsTheTextAndTheAction() => OnBar((window, time) =>
    {
        Assert.False(window.Bar.IsVisible);
        Assert.False(window.Bar.IsOpen);

        window.Bar.Show("已封存", "復原", () => { });
        window.UpdateLayout();

        Assert.True(window.Bar.IsOpen);
        Assert.Equal("已封存", window.Bar.Text);
        Assert.Contains(window.Bar.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "已封存" && Shown.IsOnScreen(t));
        Assert.Equal("復原", window.Action.Content);
        Assert.True(Shown.IsOnScreen(window.Action));
    });

    // 只是告訴使用者做完了，沒有可以反悔的事
    [Fact]
    public Task Show_WithoutAnAction_HidesTheButton() => OnBar((window, time) =>
    {
        window.Bar.Show("已封存", "復原", () => { });
        window.Bar.Show("已儲存");
        window.UpdateLayout();

        Assert.Equal("已儲存", window.Bar.Text);
        Assert.False(window.Action.IsVisible);
        window.Wait(Almost + Rest);
        Assert.False(window.Bar.IsOpen);

        window.Bar.Show("已封存", "復原", () => { });
        window.UpdateLayout();
        Assert.True(Shown.IsOnScreen(window.Action));
    });

    [Fact]
    public Task ClosesAfterShowFor() => OnBar((window, time) =>
    {
        window.Bar.Show("已封存", "復原", () => { });

        window.Wait(Almost);
        Assert.True(window.Bar.IsOpen);

        window.Wait(Rest);
        Assert.False(window.Bar.IsOpen);
        Assert.False(window.Bar.IsVisible);
        Assert.Null(window.Bar.Text);
    });

    [Fact]
    public Task PointerOver_KeepsItOpen_AndLeavingRestartsTheWait() => OnBar((window, time) =>
    {
        window.Bar.Show("已封存", "復原", () => { });
        window.UpdateLayout();

        window.MouseMove(Shown.Area(window.Bar).Center);
        Assert.True(window.Bar.IsPointerOver);
        window.Wait(TimeSpan.FromSeconds(10));
        Assert.True(window.Bar.IsOpen);

        window.MouseMove(new Point(1, 1));
        Assert.False(window.Bar.IsPointerOver);
        window.Wait(Almost);
        Assert.True(window.Bar.IsOpen);

        window.Wait(Rest);
        Assert.False(window.Bar.IsOpen);
    });

    [Fact]
    public Task KeyboardFocusOnTheAction_KeepsItOpen() => OnBar((window, time) =>
    {
        window.Bar.Show("已封存", "復原", () => { });
        window.Action.Focus(NavigationMethod.Tab);
        Assert.True(window.Bar.IsKeyboardFocusWithin);

        window.Wait(TimeSpan.FromSeconds(10));
        Assert.True(window.Bar.IsOpen);

        window.Other.Focus(NavigationMethod.Tab);
        window.Wait(Almost);
        Assert.True(window.Bar.IsOpen);

        window.Wait(Rest);
        Assert.False(window.Bar.IsOpen);
    });

    [Fact]
    public Task Action_ClosesFirst_ThenRuns() => OnBar((window, time) =>
    {
        var calls = new List<bool>();
        window.Bar.Show("已封存", "復原", () => calls.Add(window.Bar.IsOpen));

        window.Click(window.Action);

        Assert.Equal([false], calls);
        Assert.False(window.Bar.IsOpen);
    });

    [Fact]
    public Task Action_ThrowingIsNotCaught() => OnBar((window, time) =>
    {
        window.Bar.Show("已封存", "復原", () => throw new InvalidOperationException("復原失敗"));

        var thrown = Assert.Throws<InvalidOperationException>(() => window.Action.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)));

        Assert.Equal("復原失敗", thrown.Message);
        Assert.False(window.Bar.IsOpen);
    });

    [Fact]
    public Task ShowAgain_ReplacesTheAction_AndRestartsTheWait() => OnBar((window, time) =>
    {
        var calls = new List<string>();
        window.Bar.Show("已封存第一則", "復原", () => calls.Add("第一個"));
        window.Wait(Almost);

        window.Bar.Show("已封存第二則", "還原", () => calls.Add("第二個"));
        window.Wait(Almost);
        Assert.True(window.Bar.IsOpen);
        Assert.Equal("已封存第二則", window.Bar.Text);
        Assert.Equal("還原", window.Action.Content);

        window.Click(window.Action);
        Assert.Equal(["第二個"], calls);

        // 滑鼠還停在按鈕上的話，新的訊息列一出現就算滑鼠在上面，不會計時
        window.MouseMove(new Point(1, 1));
        window.Bar.Show("已封存第三則", "復原", () => { });
        window.Wait(Almost);
        Assert.True(window.Bar.IsOpen);
        window.Wait(Rest);
        Assert.False(window.Bar.IsOpen);
    });

    [Fact]
    public Task Close_StopsTheTimer() => OnBar((window, time) =>
    {
        window.Bar.Show("已封存", "復原", () => { });
        window.Wait(Almost);

        window.Bar.Close();
        Assert.False(window.Bar.IsOpen);

        window.Bar.Show("又封存一則", "復原", () => { });
        window.Wait(Almost);
        Assert.True(window.Bar.IsOpen);

        window.Wait(Rest);
        Assert.False(window.Bar.IsOpen);
    });

    [Fact]
    public Task ActionTip_IsTheActionsToolTip() => OnBar((window, time) =>
    {
        Assert.Null(window.Bar.ActionTip);
        window.Bar.Show("已封存", "復原", () => { });
        Assert.Null(ToolTip.GetTip(window.Action));

        window.Bar.ActionTip = "Ctrl+Z";
        Assert.Equal("Ctrl+Z", ToolTip.GetTip(window.Action));

        window.Bar.Show("又封存一則", "復原", () => { });
        Assert.Equal("Ctrl+Z", ToolTip.GetTip(window.Action));

        window.Bar.ActionTip = null;
        Assert.Null(ToolTip.GetTip(window.Action));
    });

    [Fact]
    public Task Show_IsAnnouncedByScreenReaders_EveryTimeItOpens() => OnBar((window, time) =>
    {
        var message = Assert.Single(window.Bar.GetVisualDescendants().OfType<TextBlock>(), t => t.Classes.Contains("message"));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(message));

        var peer = ControlAutomationPeer.CreatePeerForElement(message);
        var announced = new List<object?>();
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty && e.NewValue is not null and not "")
                announced.Add(e.NewValue);
        };

        window.Bar.Show("已封存", "復原", () => { });
        window.Bar.Close();
        window.Bar.Show("已封存", "復原", () => { });

        Assert.Equal(["已封存", "已封存"], announced);
        Assert.Equal(AutomationLiveSetting.Polite, peer.GetLiveSetting());
    });

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1000)]
    [InlineData(4_294_967_295)]
    public Task ShowFor_RejectsValuesTheTimerCannotUse(long milliseconds) => HeadlessApp.Run(() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new MessageBar().ShowFor = TimeSpan.FromMilliseconds(milliseconds)));

    [Fact]
    public Task ShowFor_RejectsInfinite() => HeadlessApp.Run(() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new MessageBar().ShowFor = Timeout.InfiniteTimeSpan));

    [Fact]
    public Task WithMotion_StaysVisibleWhileFading_ThenHides() => OnBar((window, time) =>
    {
        window.Look.Motion = true;
        window.Bar.Show("已封存", "復原", () => { });
        window.UpdateLayout();

        window.Bar.Close();

        // 程式判斷用 IsOpen，一關就是 false。畫面上淡出跑完才藏起來
        Assert.False(window.Bar.IsOpen);
        Assert.True(window.Bar.IsVisible);

        PlayAnimations();
        Assert.False(window.Bar.IsVisible);
    });

    [Fact]
    public Task WithMotion_ShowWhileFading_KeepsItVisible() => OnBar((window, time) =>
    {
        window.Look.Motion = true;
        window.Bar.Show("已封存", "復原", () => { });
        window.UpdateLayout();
        window.Bar.Close();

        window.Bar.Show("已刪除", "復原", () => { });
        PlayAnimations();

        Assert.True(window.Bar.IsOpen);
        Assert.True(window.Bar.IsVisible);
        Assert.Equal("已刪除", window.Bar.Text);
    });

    // 淡出跑完到真的藏起來之間，不能有一格回到原本的樣子，看起來會閃一下
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WithMotion_NeverComesBack_WhileFading(bool byAction) => OnBar((window, time) =>
    {
        window.Look.Motion = true;
        window.Bar.Show("已封存", "復原", () => { });
        var still = 0;
        HeadlessApp.PlayAnimationsUntil(() => window.Bar.Opacity == 1 && ++still > 10);
        var frames = HeadlessApp.RecordFrames(window.Bar);

        if (byAction) window.Click(window.Action);
        else window.Bar.Close();
        HeadlessApp.PlayAnimationsUntil(() => !window.Bar.IsVisible);

        var seen = frames.Select(f => f.Opacity).ToList();
        Assert.True(seen.Distinct().Count() > 2, $"沒有淡出：{string.Join("、", seen)}");
        Assert.Equal(seen.OrderDescending(), seen);
    });

    // 動畫的時鐘是真的時間，要真的等，再讓畫面跑幾格
    private static void PlayAnimations()
    {
        for (var i = 0; i < 4; i++)
        {
            HeadlessApp.RunDispatcherFor(TimeSpan.FromMilliseconds(100));
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static Task OnBar(Action<BarWindow, FakeTimeProvider> test) => HeadlessApp.Run(() =>
    {
        var time = new FakeTimeProvider();
        using var window = new BarWindow(time);
        test(window, time);
    });

    /// <summary>照一般程式的用法，把訊息列放在視窗下方，上面有一個按鈕。操作都是真的按鍵盤和滑鼠。</summary>
    private sealed class BarWindow : Window, IDisposable
    {
        private readonly FakeTimeProvider _time;

        public BarWindow(FakeTimeProvider time)
        {
            _time = time;
            (Width, Height) = (480, 200);
            Bar = new MessageBar(time) { Margin = new Thickness(12), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom };
            Other = new Button { Content = "上面的按鈕", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            Content = new Grid { Children = { Other, Bar } };
            Look = new LookManager(this);
            Look.Apply(Looks.All[0]);
            Show();
            UpdateLayout();
        }

        public MessageBar Bar { get; }

        public Button Other { get; }

        public LookManager Look { get; }

        public Button Action
        {
            get
            {
                UpdateLayout();
                return Assert.Single(Bar.GetVisualDescendants().OfType<Button>());
            }
        }

        /// <summary>讓時間過去，並做完計時器排進畫面執行緒的工作。</summary>
        public void Wait(TimeSpan time)
        {
            _time.Advance(time);
            Dispatcher.UIThread.RunJobs();
            UpdateLayout();
        }

        public void Click(Control control)
        {
            var center = Shown.Area(control).Center;
            this.MouseDown(center, MouseButton.Left);
            this.MouseUp(center, MouseButton.Left);
            UpdateLayout();
        }

        public void Dispose() => Close();
    }
}
