using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class LookManagerTests
{
    private static readonly Appearance LightTeal = new(LookStyle.Cards, ColorMode.Light, AccentColor.Teal);

    private static readonly Appearance DarkCoral = new(LookStyle.Lines, ColorMode.Dark, AccentColor.Coral);

    [Fact]
    public Task NewManager_AppliesTheDefault() => HeadlessApp.Run(() =>
    {
        using var gallery = new GalleryWindow();

        Assert.Equal(Palette.Get(dark: false, AccentColor.System, LookManager.SystemAccent()), gallery.Look.Colors);
        Assert.Equal(gallery.Look.Colors.Background, ColorOf(gallery.Background));
        Assert.Contains("cards", gallery.Classes);
    });

    [Fact]
    public Task Apply_ChangesColorsAtOnce() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(LightTeal);
        _ = Picture.Of(gallery);

        gallery.Look.Apply(DarkCoral);

        // 還沒重新畫之前，控制項拿到的就已經是新的顏色
        var expected = Palette.Get(dark: true, AccentColor.Coral);
        Assert.Equal(expected, gallery.Look.Colors);
        Assert.Equal(expected.Background, ColorOf(gallery.Background));
        Assert.Equal(expected.Text, ColorOf(gallery.Heading.Foreground));
        Assert.Equal(expected.Accent, ColorOf(gallery.Primary.Background));
        Assert.Equal(expected.AccentBackground, ColorOf(gallery.CheckedChip.Background));
        Assert.Equal(expected.Card, ColorOf(gallery.Input.Background));

        var picture = Picture.Of(gallery);
        Assert.Equal(expected.Background, picture[picture.Width - 2, picture.Height - 2]);
        Assert.Equal(expected.Panel, picture[2, picture.Height - 2]);
    });

    [Fact]
    public Task Apply_ChangesTheStyleAtOnce() => HeadlessApp.OnGallery(gallery =>
    {
        var heights = new List<double>();
        foreach (var style in new[] { LookStyle.Cards, LookStyle.Lines, LookStyle.Compact })
        {
            gallery.Look.Apply(LightTeal with { Style = style });
            gallery.UpdateLayout();

            heights.Add(gallery.Item.Bounds.Height);
            Assert.Equal(style == LookStyle.Cards ? gallery.Look.Colors.Accent : gallery.Look.Colors.Subtle, ColorOf(gallery.TileIcon.Stroke));
            Assert.Equal([style.ToString().ToLowerInvariant()], gallery.Classes.Intersect(["cards", "lines", "compact"]));
        }

        Assert.True(heights[0] > heights[1] && heights[1] > heights[2], $"每一列的高度：{string.Join("、", heights)}");
    });

    [Fact]
    public Task SwitchingLooks_LeavesNothingBehind() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in Looks.All.Concat(Looks.All.Reverse()))
        {
            gallery.Look.Apply(look);
            var switched = Picture.Of(gallery);

            using var fresh = new GalleryWindow();
            fresh.Look.Apply(look);
            fresh.Show();

            Assert.True(switched.Pixels.SequenceEqual(Picture.Of(fresh).Pixels), $"換成 {look} 之後，和直接用這個外觀打開的視窗不一樣。");
        }
    });

    [Fact]
    public Task SystemMode_FollowsTheSystem() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(LightTeal with { Mode = ColorMode.System });
        Expect(dark: false);

        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        Expect(dark: true);

        Application.Current.RequestedThemeVariant = ThemeVariant.Light;
        Expect(dark: false);

        void Expect(bool dark)
        {
            var expected = Palette.Get(dark, AccentColor.Teal);
            Assert.Equal(expected, gallery.Look.Colors);
            Assert.Equal(expected.Background, ColorOf(gallery.Background));
            Assert.Equal(dark ? ThemeVariant.Dark : ThemeVariant.Light, gallery.ActualThemeVariant);
            Assert.Equal(expected.Panel, Picture.Of(gallery)[2, 2]);
        }
    });

    [Fact]
    public Task FixedMode_DoesNotFollowTheSystem() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(LightTeal);
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        Assert.Equal(Palette.Get(dark: false, AccentColor.Teal), gallery.Look.Colors);

        // 換回跟著系統時，要用系統現在的明暗
        gallery.Look.Apply(LightTeal with { Mode = ColorMode.System });
        Assert.Equal(Palette.Get(dark: true, AccentColor.Teal), gallery.Look.Colors);

        gallery.Look.Apply(LightTeal with { Mode = ColorMode.Dark });
        Application.Current.RequestedThemeVariant = ThemeVariant.Light;
        Assert.Equal(Palette.Get(dark: true, AccentColor.Teal), gallery.Look.Colors);
    });

    [Fact]
    public Task SystemMode_TreatsAThemeBasedOnDark_AsDark() => HeadlessApp.OnGallery(gallery =>
    {
        Application.Current!.RequestedThemeVariant = new ThemeVariant("Midnight", ThemeVariant.Dark);

        Assert.Equal(Palette.Get(dark: true, AccentColor.System, LookManager.SystemAccent()), gallery.Look.Colors);
    });

    [Fact]
    public Task TwoWindows_CanLookDifferent() => HeadlessApp.OnGallery(first =>
    {
        using var second = new GalleryWindow();
        second.Show();

        first.Look.Apply(LightTeal);
        second.Look.Apply(DarkCoral);

        Assert.Equal(Palette.Get(dark: false, AccentColor.Teal).Accent, ColorOf(first.Primary.Background));
        Assert.Equal(Palette.Get(dark: true, AccentColor.Coral).Accent, ColorOf(second.Primary.Background));
    });

    [Fact]
    public Task Swatches_AreEveryAccent_InTheCurrentMode() => HeadlessApp.OnGallery(gallery =>
    {
        foreach (var look in new[] { LightTeal, DarkCoral })
        {
            gallery.Look.Apply(look);
            var dark = look.Mode == ColorMode.Dark;
            foreach (var accent in Enum.GetValues<AccentColor>())
            {
                Assert.True(gallery.TryFindResource($"DeskKitSwatch{accent}Brush", gallery.ActualThemeVariant, out var brush), $"沒有 {accent} 的色塊");
                Assert.Equal(Palette.Get(dark, accent, LookManager.SystemAccent()).Accent, ColorOf(brush as IBrush));
            }
        }
    });

    [Fact]
    public Task ResourcesReplacedAfterwards_AreFilledAgainByApply() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Resources = new ResourceDictionary();

        gallery.Look.Apply(DarkCoral);

        Assert.Equal(gallery.Look.Colors.Accent, ColorOf(gallery.Primary.Background));
    });

    [Fact]
    public Task Applying_DoesNotPileUpResources() => HeadlessApp.OnGallery(gallery =>
    {
        var before = gallery.Resources.MergedDictionaries.Count;

        gallery.Look.Apply(DarkCoral);
        gallery.Look.Apply(LightTeal);

        Assert.Equal(before, gallery.Resources.MergedDictionaries.Count);
    });

    [Fact]
    public Task ApplyInsideAnotherApply_LeavesNothingBehind_AndTheLastOneWins() => HeadlessApp.OnGallery(gallery =>
    {
        // 程式可以在顏色改變的時候又換外觀
        gallery.Look.Apply(LightTeal);
        var before = gallery.Resources.MergedDictionaries.Count;
        var nested = 0;
        gallery.ResourcesChanged += (_, _) =>
        {
            if (nested++ == 0)
                gallery.Look.Apply(DarkCoral);
        };

        gallery.Look.Apply(LightTeal with { Accent = AccentColor.Blue });

        Assert.InRange(nested, 2, int.MaxValue);
        Assert.Equal(before, gallery.Resources.MergedDictionaries.Count);
        Assert.Equal(Palette.Get(dark: true, AccentColor.Coral), gallery.Look.Colors);
        Assert.Equal(gallery.Look.Colors.Accent, ColorOf(gallery.Primary.Background));

        gallery.Look.Apply(LightTeal);
        Assert.Equal(before, gallery.Resources.MergedDictionaries.Count);
        Assert.Equal(gallery.Look.Colors.Accent, ColorOf(gallery.Primary.Background));
    });

    [Fact]
    public Task Fonts_AreTheOnesOfTheSystem() => HeadlessApp.OnGallery(gallery =>
    {
        // 只看指定的名稱，不管這台電腦有沒有安裝
        Assert.Equal(["Segoe UI", "Microsoft JhengHei UI", "PingFang TC"], gallery.Heading.FontFamily.FamilyNames);
        Assert.Equal(["Segoe UI", "Microsoft JhengHei UI", "PingFang TC"], gallery.Input.FontFamily.FamilyNames);

        gallery.Choice.IsDropDownOpen = true;
        Assert.All(gallery.Choice.GetRealizedContainers(), item =>
            Assert.Equal(["Segoe UI", "Microsoft JhengHei UI", "PingFang TC"], ((ComboBoxItem)item).FontFamily.FamilyNames));
    });

    [Fact]
    public Task ReplacedFluentResources_ReallyExistInFluent() => HeadlessApp.OnGallery(gallery =>
    {
        var ours = Assert.IsAssignableFrom<ResourceDictionary>(gallery.Resources.MergedDictionaries.Last());
        var replaced = ours.Where(r => !((string)r.Key).StartsWith("DeskKit", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(replaced);

        // 名稱打錯，或 Avalonia 改版換了名稱，我們的顏色就不會有作用，也不會有錯誤訊息
        foreach (var (key, value) in replaced)
        {
            Assert.True(Application.Current!.TryGetResource(key, ThemeVariant.Light, out var original), $"Fluent 沒有 {key}。");
            Assert.True(original is IBrush ? value is IBrush : original!.GetType() == value!.GetType(), $"{key} 原本是 {original.GetType().Name}。");
        }
    });

    [Fact]
    public Task InvalidAppearance_IsRejected_AndChangesNothing() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(LightTeal);

        Assert.Throws<ArgumentNullException>(() => gallery.Look.Apply(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => gallery.Look.Apply(DarkCoral with { Style = (LookStyle)9 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => gallery.Look.Apply(DarkCoral with { Mode = (ColorMode)9 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => gallery.Look.Apply(DarkCoral with { Accent = (AccentColor)9 }));
        Assert.Throws<ArgumentNullException>(() => new LookManager(null!));

        ExpectLightTeal(gallery);
    });

    [Fact]
    public Task OtherThreads_AreRejected_AndChangeNothing() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(LightTeal);

        Assert.IsType<InvalidOperationException>(OnOtherThread(() => gallery.Look.Apply(DarkCoral)));
        Assert.IsType<InvalidOperationException>(OnOtherThread(() => _ = new LookManager(gallery)));
        var brush = gallery.Primary.Background;
        Assert.IsType<InvalidOperationException>(OnOtherThread(() => ColorOf(brush)));
        Assert.Null(OnOtherThread(() => Assert.Equal(Palette.Get(dark: false, AccentColor.Teal), gallery.Look.Colors)));

        ExpectLightTeal(gallery);
    });

    [Fact]
    public Task ManagerThatCouldNotBeCreated_DoesNotTouchTheWindowLater() => HeadlessApp.OnGallery(gallery =>
    {
        gallery.Look.Apply(new Appearance(LookStyle.Cards, ColorMode.System, AccentColor.Coral));
        Assert.IsType<InvalidOperationException>(OnOtherThread(() => _ = new LookManager(gallery)));

        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;

        Assert.Equal(Palette.Get(dark: true, AccentColor.Coral).Accent, ColorOf(gallery.Primary.Background));
    });

    [Fact]
    public Task AfterTheWindowCloses_NothingHappens() => HeadlessApp.Run(() =>
    {
        var gallery = new GalleryWindow();
        gallery.Show();
        gallery.Look.Apply(LightTeal with { Mode = ColorMode.System });
        gallery.Close();

        gallery.Look.Apply(DarkCoral);
        gallery.RequestedThemeVariant = ThemeVariant.Dark;

        Assert.Equal(Palette.Get(dark: false, AccentColor.Teal), gallery.Look.Colors);
        Assert.Contains("cards", gallery.Classes);
    });

    [Fact]
    public Task ClosedWindow_IsNotKeptAlive() => HeadlessApp.RunAsync(async () =>
    {
        // 打開、關閉和檢查要在同一次 RunAsync。每次都是新的 Application 和 Dispatcher，
        // 分成兩次就是在一個 Avalonia 打開視窗，到另一個 Avalonia 檢查
        var (manager, window) = OpenAndClose();

        await HeadlessApp.Until(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return !window.IsAlive;
        });
        GC.KeepAlive(manager);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (LookManager, WeakReference) OpenAndClose()
        {
            var window = new Window();
            var manager = new LookManager(window);
            window.Show();
            _ = Picture.Of(window);
            window.Close();
            return (manager, new WeakReference(window));
        }
    });

    private static Exception? OnOtherThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => error = Record.Exception(action));
        thread.Start();
        thread.Join();
        return error;
    }

    private static void ExpectLightTeal(GalleryWindow gallery)
    {
        Assert.Equal(Palette.Get(dark: false, AccentColor.Teal), gallery.Look.Colors);
        Assert.Equal(gallery.Look.Colors.Accent, ColorOf(gallery.Primary.Background));
        Assert.Equal(ThemeVariant.Light, gallery.ActualThemeVariant);
        Assert.Equal(["cards"], gallery.Classes.Intersect(["cards", "lines", "compact"]));
    }

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
}
