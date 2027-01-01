using System.Reflection;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class MotionTests
{
    [Fact]
    public Task Motion_AndMica_AreOffByDefault_AndShowAsClasses() => HeadlessApp.OnGallery(gallery =>
    {
        Assert.False(gallery.Look.Motion);
        Assert.False(gallery.Look.Mica);
        Assert.DoesNotContain("motion", gallery.Classes);

        gallery.Look.Motion = true;
        gallery.Look.Mica = true;

        Assert.Contains("motion", gallery.Classes);
        Assert.Contains("mica", gallery.Classes);
        Assert.Contains(WindowTransparencyLevel.Mica, gallery.TransparencyLevelHint);
        Assert.Equal(Avalonia.Media.Colors.Transparent, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(gallery.Background).Color);

        gallery.Look.Motion = false;
        gallery.Look.Mica = false;

        Assert.DoesNotContain("motion", gallery.Classes);
        Assert.Empty(gallery.TransparencyLevelHint);
        Assert.NotEqual(Avalonia.Media.Colors.Transparent, Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(gallery.Background).Color);
    });

    // 滑鼠很快掃過一整排時，每一個都是剛要變就又改回去。Avalonia 的 DoubleTransition 會先跳到另一頭再變回來，看起來閃一下
    [Theory]
    [InlineData(0)]
    [InlineData(5000)]
    public Task FadeTransition_ChangedBackAtOnce_StaysWhereItIs(int delay) => HeadlessApp.OnGallery(gallery =>
    {
        var box = new Border
        {
            Width = 20,
            Height = 20,
            Transitions = [new FadeTransition { Property = Avalonia.Visual.OpacityProperty, Delay = TimeSpan.FromMilliseconds(delay), Duration = TimeSpan.FromSeconds(5) }],
        };
        gallery.Nav.GetVisualAncestors().OfType<Panel>().First().Children.Add(box);
        gallery.UpdateLayout();
        var seen = new List<double>();
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Visual.OpacityProperty) seen.Add(box.Opacity);
        };

        box.Opacity = 0;
        box.Opacity = 1;
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        Assert.NotEmpty(seen);
        Assert.All(seen, opacity => Assert.InRange(opacity, 0.9, 1));
    });

    [Fact]
    public Task FadeTransition_EndsExactlyAtTheNewValue() => HeadlessApp.RunAsync(async () =>
    {
        var box = new Border { Transitions = [new FadeTransition { Property = Avalonia.Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(40) }] };
        var window = new Window { Content = box };
        window.Show();
        var seen = new List<double>();
        box.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Visual.OpacityProperty) seen.Add(box.Opacity);
        };

        box.Opacity = 0;
        HeadlessApp.PlayAnimationsUntil(() => box.Opacity == 0);

        Assert.True(seen[0] is > 0.9 and < 1, $"第一格就變成 {seen[0]}");
        window.Close();
        await Task.CompletedTask;
    });

    [Fact]
    public Task Entrance_DoesNothing_WithoutMotion() => HeadlessApp.OnGallery(gallery =>
    {
        var page = new Border { IsVisible = false };
        Entrance.SetKind(page, EntranceKind.Up);
        gallery.Nav.GetVisualAncestors().OfType<Panel>().First().Children.Add(page);

        page.IsVisible = true;

        Assert.Equal(1, page.Opacity);
        Assert.Null(page.RenderTransform);
    });

    [Fact]
    public Task Entrance_Runs_WithMotion_AndEndsFullyShown() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Motion = true;
        var page = new Border { IsVisible = false, Width = 20, Height = 20 };
        Entrance.SetKind(page, EntranceKind.Up);
        gallery.Nav.GetVisualAncestors().OfType<Panel>().First().Children.Add(page);

        page.IsVisible = true;
        Assert.IsType<Avalonia.Media.TranslateTransform>(page.RenderTransform);

        HeadlessApp.PlayAnimationsUntil(() => page.Opacity == 1);

        Assert.Equal(0, ((Avalonia.Media.TranslateTransform)page.RenderTransform!).Y);
    });

    // 前一段沒有停掉的話，Avalonia 會在新的跑完之後把舊的從頭再跑一遍，看起來多閃一下
    [Fact]
    public Task Entrance_PlayedAgainBeforeItEnds_OnlyRunsTheNewOne() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Motion = true;
        var shift = new TranslateTransform();
        var page = new Border { Width = 20, Height = 20, RenderTransform = shift };
        gallery.Nav.GetVisualAncestors().OfType<Panel>().First().Children.Add(page);
        var starts = new List<double>();
        shift.PropertyChanged += (_, e) =>
        {
            if (e.Property == TranslateTransform.XProperty && Math.Abs(shift.X) == 16)
                starts.Add(shift.X);
        };

        Entrance.Play(page, EntranceKind.FromRight);
        Entrance.Play(page, EntranceKind.FromLeft);

        // 停下來之後再多等幾格，才知道不會又動起來
        var still = 0;
        HeadlessApp.PlayAnimationsUntil(() => page.Opacity == 1 && shift.X == 0 && ++still > 10);
        Assert.Equal([-16], starts);
    });

    // 藏著的時候換了按鈕，視窗的高度也改過。Avalonia 只重新量、不重新排，按鈕會疊在一起或跑到外面
    [Fact]
    public Task OpeningABar_LaysOutWhatChangedWhileItWasHidden() => HeadlessApp.Run(() =>
    {
        var (first, second) = (new Button { Content = "放棄修改", IsVisible = false }, new Button { Content = "儲存" });
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { first, second } };
        DockPanel.SetDock(buttons, Dock.Right);
        var bar = new Border { IsVisible = false, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom, Child = new DockPanel { Children = { buttons, new TextBlock { Text = "還沒儲存" } } } };
        var outer = new Panel { Height = 400, Width = 500, Children = { bar } };
        var window = new Window { Content = outer };
        window.Show();
        Entrance.SetIsOpen(bar, true);
        window.UpdateLayout();
        Entrance.SetIsOpen(bar, false);
        window.UpdateLayout();

        first.IsVisible = true;
        outer.Height = 300;
        window.UpdateLayout();
        Entrance.SetIsOpen(bar, true);
        window.UpdateLayout();

        Assert.Equal(first.Bounds.Width + second.Bounds.Width, buttons.Bounds.Width);
        Assert.Equal(500, Shown.WholeArea(second).Right - Shown.WholeArea(outer).Left);
        window.Close();
    });

    [Fact]
    public Task IsOpen_ShowsAndHidesAtOnce_WithoutMotion() => HeadlessApp.OnGallery(gallery =>
    {
        var bar = Floating(gallery);
        Assert.False(bar.IsVisible);

        Entrance.SetIsOpen(bar, true);
        Assert.True(bar.IsVisible);
        Assert.Equal(1, bar.Opacity);

        Entrance.SetIsOpen(bar, false);
        Assert.False(bar.IsVisible);
        Assert.Null(bar.RenderTransform);
    });

    // 從下面上來，往下收起來，跑完才藏。藏起來之前不能有一格回到原本的樣子
    [Fact]
    public Task IsOpen_RisesIn_AndSinksOut_WithMotion() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Motion = true;
        var bar = Floating(gallery);
        var seen = HeadlessApp.RecordFrames(bar);

        // 動畫要到下一格才套用第一個值，在那之前也不能看到完整的樣子
        Entrance.SetIsOpen(bar, true);
        Assert.Equal((0, 16), (bar.Opacity, Shift(bar)));
        HeadlessApp.PlayAnimationsUntil(() => bar.Opacity == 1 && Shift(bar) == 0);
        Assert.True(seen.Count > 2, "沒有淡入");
        Assert.Equal(seen.Select(s => s.Opacity).Order(), seen.Select(s => s.Opacity));

        seen.Clear();
        Entrance.SetIsOpen(bar, false);
        Assert.True(bar.IsVisible);
        HeadlessApp.PlayAnimationsUntil(() => !bar.IsVisible);
        Assert.True(seen.Count > 2, "沒有淡出");
        Assert.Equal(seen.Select(s => s.Opacity).OrderDescending(), seen.Select(s => s.Opacity));
        Assert.Contains(seen, s => s.Y > 4);

        // 下次放出來時要從頭來，不能停在看不見
        Entrance.SetIsOpen(bar, true);
        HeadlessApp.PlayAnimationsUntil(() => bar.Opacity == 1 && Shift(bar) == 0);
        Assert.True(bar.IsVisible);
    });

    // 收到一半又放出來：從現在的樣子接著動，不能先跳回最下面，跑完也不能被前一次藏起來
    [Fact]
    public Task IsOpen_ChangedBackHalfway_ContinuesFromWhereItIs() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Motion = true;
        var bar = Floating(gallery);
        Entrance.SetIsOpen(bar, true);
        HeadlessApp.PlayAnimationsUntil(() => bar.Opacity == 1 && Shift(bar) == 0);

        Entrance.SetIsOpen(bar, false);
        HeadlessApp.PlayAnimationsUntil(() => bar.Opacity < 0.9);
        var (opacity, seen) = (bar.Opacity, HeadlessApp.RecordFrames(bar));
        Entrance.SetIsOpen(bar, true);

        Assert.Equal(opacity, bar.Opacity, 0.001);
        var still = 0;
        HeadlessApp.PlayAnimationsUntil(() => bar.Opacity == 1 && ++still > 10);
        Assert.True(bar.IsVisible);
        Assert.Equal(seen.Select(s => s.Opacity).Order(), seen.Select(s => s.Opacity));
    });

    private static Border Floating(GalleryWindow gallery)
    {
        var bar = new Border { Classes = { "floating" }, IsVisible = false, Width = 20, Height = 20 };
        gallery.Nav.GetVisualAncestors().OfType<Panel>().First().Children.Add(bar);
        return bar;
    }

    private static double Shift(Visual visual) => (visual.RenderTransform as TranslateTransform)?.Y ?? 0;

    // 深色主題上，滑鼠移到選單的一列，底色從透明變成深灰，中間以前會變成一大塊亮灰色
    [Fact]
    public Task Background_NeverFlashes_WhileItChanges() => HeadlessApp.OnGallery(gallery =>
    {
        var flashes = new List<string>();
        foreach (var look in Looks.All.Where(l => l.Accent == AccentColor.Teal))
        {
            gallery.Look.Apply(look);
            gallery.Look.Motion = true;
            gallery.UpdateLayout();
            var fading = gallery.GetVisualDescendants().OfType<TemplatedControl>()
                .Where(c => c.IsEffectivelyEnabled)
                .Select(c => (Control: c, Transition: c.Transitions?.OfType<TransitionBase>().SingleOrDefault(t => t.Property == TemplatedControl.BackgroundProperty)!))
                .Where(f => f.Transition is not null).ToList();
            Assert.All(new Control[] { gallery.Flat, gallery.Chip, gallery.Item, gallery.Primary, gallery.Nav.GetVisualDescendants().OfType<RadioButton>().First() }, c => Assert.Contains(fading, f => f.Control == c));

            // 平常、滑過、按住各是什麼底色，先關掉動畫才量得到
            gallery.Look.Motion = false;
            foreach (var (control, transition) in fading)
            {
                var surface = Shown.On(default, (IBrush)gallery.FindResource(gallery.Sidebar.IsVisualAncestorOf(control) ? "DeskKitPanelBrush" : "DeskKitBackgroundBrush")!, 1);
                var center = Shown.Area(control).Center;
                var rest = control.Background;
                gallery.MouseMove(center);
                var over = control.Background;
                gallery.MouseDown(center, MouseButton.Left);
                var pressed = control.Background;
                gallery.MouseMove(new Avalonia.Point(1, 1));
                gallery.MouseUp(new Avalonia.Point(1, 1), MouseButton.Left);

                foreach (var (from, to) in new[] { (rest, over), (over, rest), (over, pressed), (pressed, over), (pressed, rest) })
                {
                    var (start, end) = (Shown.On(surface, from, 1), Shown.On(surface, to, 1));
                    flashes.AddRange(Halfway(transition, from, to).Select(b => Shown.On(surface, b, 1))
                        .Where(c => !(IsBetween(start.R, c.R, end.R) && IsBetween(start.G, c.G, end.G) && IsBetween(start.B, c.B, end.B)))
                        .Select(c => $"{look.Style}、{look.Mode}，{Shown.Describe(control)}：從 {start} 變成 {end}，中間是 {c}"));
                }
            }
        }

        Assert.True(flashes.Count == 0, string.Join('\n', flashes));

        static bool IsBetween(byte a, byte now, byte b) => now >= Math.Min(a, b) - 1 && now <= Math.Max(a, b) + 1;
    });

    [Fact]
    public Task BackgroundTransition_FadesTheColorIn_AndSwitchesOtherBrushesHalfway() => HeadlessApp.Run(() =>
    {
        var fade = new BackgroundTransition();
        var gray = new SolidColorBrush(Color.Parse("#343434"));
        var half = new SolidColorBrush(Color.Parse("#343434"), 0.5);
        var gradient = new LinearGradientBrush();

        // 一直是同一個灰色，只有透明度在變
        Assert.Equal(["#40343434", "#80343434", "#BF343434"], Halfway(fade, Brushes.Transparent, gray).Select(Hex));
        Assert.Equal(["#20343434", "#40343434", "#60343434"], Halfway(fade, Brushes.Transparent, half).Select(Hex));
        Assert.Equal([gray, gradient, gradient], Halfway(fade, gray, gradient));
        Assert.Equal([null, gray, gray], Halfway(fade, null, gray));

        static string Hex(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color is var c ? $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}" : "";
    });

    // 動畫照真的時間走，電腦忙的時候拍不到中間，所以直接問漸變走到四分之一、一半、四分之三是什麼。Avalonia 沒有公開這個方法
    private static IBrush?[] Halfway(TransitionBase transition, IBrush? from, IBrush? to)
    {
        var seen = new List<IBrush?>();
        var ask = transition.GetType().GetMethod("DoTransition", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((IObservable<IBrush?>)ask.Invoke(transition, [new Steps(0.25, 0.5, 0.75), from, to])!).Subscribe(new Seen(seen));
        Assert.Equal(3, seen.Count);
        return [.. seen];
    }

    private sealed class Steps(params double[] steps) : IObservable<double>
    {
        public IDisposable Subscribe(IObserver<double> observer)
        {
            foreach (var step in steps) observer.OnNext(step);
            return new CancellationTokenSource();
        }
    }

    private sealed class Seen(List<IBrush?> seen) : IObserver<IBrush?>
    {
        public void OnNext(IBrush? value) => seen.Add(value);

        public void OnCompleted()
        {
        }

        public void OnError(Exception error) => throw error;
    }

    [Fact]
    public Task SelectedNavRow_HasTheIndicator_AndNormalTextColor() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.UpdateLayout();
        var rows = gallery.Nav.GetVisualDescendants().OfType<RadioButton>().ToList();
        var selected = Assert.Single(rows, r => r.IsChecked == true);
        var other = rows.First(r => r.IsChecked != true);

        Assert.True(Indicator(selected).IsVisible);
        Assert.False(Indicator(other).IsVisible);
        Assert.Same(gallery.FindResource("DeskKitTextBrush"), selected.Foreground);
        Assert.Same(gallery.FindResource("DeskKitSubtleHoverBrush"), selected.Background);

        static Border Indicator(RadioButton row) => row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Indicator");
    });

    [Fact]
    public Task ProgressBar_UsesTheLookColors() => HeadlessApp.OnGallery(gallery =>
    {
        var bar = new ProgressBar { IsIndeterminate = true };
        gallery.Nav.GetVisualAncestors().OfType<Panel>().First().Children.Add(bar);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(gallery.FindResource("DeskKitAccentBrush"), bar.Foreground);
        Assert.Same(gallery.FindResource("DeskKitLineBrush"), bar.Background);
    });
}
