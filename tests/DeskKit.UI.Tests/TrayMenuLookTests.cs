using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DeskKit.Core.Look;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class TrayMenuLookTests
{
    private static readonly Appearance DarkCoral = new(LookStyle.Cards, ColorMode.Dark, AccentColor.Coral);
    private static readonly Appearance LightTeal = new(LookStyle.Cards, ColorMode.Light, AccentColor.Teal);

    // 和 Avalonia 在 Windows 上畫常駐圖示選單的小視窗一樣：沒有框、沒有底色，內容是 MenuFlyoutPresenter
    private static Window MenuWindow() => new()
    {
        WindowDecorations = WindowDecorations.None,
        SizeToContent = SizeToContent.WidthAndHeight,
        Background = null,
        Content = new MenuFlyoutPresenter { ItemsSource = new object[] { new MenuItem { Header = "打開" }, new MenuItem { Header = "-" }, new MenuItem { Header = "結束" } } },
    };

    [Fact]
    public Task Follow_GivesAMenuWindowTheCurrentLook() => HeadlessApp.Run(() =>
    {
        using var follow = TrayMenuLook.Follow(() => DarkCoral);
        var window = MenuWindow();

        window.Show();
        window.UpdateLayout();

        Assert.Contains("deskkit", window.Classes);
        Assert.Equal(ThemeVariant.Dark, window.RequestedThemeVariant);
        Assert.Equal(Palette.Get(dark: true, AccentColor.Coral).Card, ColorOf(MenuRoot(window).Background));

        // 視窗本身要維持沒有底色，選單的圓角外面才不會露出方形的底
        Assert.Null(window.Background);
        window.Close();
    });

    [Fact]
    public Task Follow_UsesTheAppearanceWhenTheMenuOpens() => HeadlessApp.Run(() =>
    {
        var appearance = DarkCoral;
        using var follow = TrayMenuLook.Follow(() => appearance);
        var first = MenuWindow();
        first.Show();
        first.Close();

        appearance = LightTeal;
        var second = MenuWindow();
        second.Show();
        second.UpdateLayout();

        Assert.Equal(ThemeVariant.Light, second.RequestedThemeVariant);
        Assert.Equal(Palette.Get(dark: false, AccentColor.Teal).Card, ColorOf(MenuRoot(second).Background));
        second.Close();
    });

    [Fact]
    public Task Follow_LeavesOtherWindowsAlone() => HeadlessApp.Run(() =>
    {
        using var follow = TrayMenuLook.Follow(() => DarkCoral);
        var plain = new Window { Content = new TextBlock { Text = "不是選單" } };
        var managed = new Window { Content = new MenuFlyoutPresenter() };
        new LookManager(managed).Apply(LightTeal);

        plain.Show();
        managed.Show();

        Assert.DoesNotContain("deskkit", plain.Classes);
        Assert.Equal(ThemeVariant.Light, managed.RequestedThemeVariant);
        plain.Close();
        managed.Close();
    });

    [Fact]
    public Task Follow_StopsAfterDispose() => HeadlessApp.Run(() =>
    {
        TrayMenuLook.Follow(() => DarkCoral).Dispose();
        var window = MenuWindow();

        window.Show();

        Assert.DoesNotContain("deskkit", window.Classes);
        window.Close();
    });

    [Fact]
    public void Follow_NeedsAnAppearance() => Assert.Throws<ArgumentNullException>(() => TrayMenuLook.Follow(null!));

    // 選單項目的圖示是程式自己畫的點陣圖，要用和選單一樣的顏色畫
    [Fact]
    public Task ColorsFor_IsWhatTheMenuUses() => HeadlessApp.Run(() =>
    {
        var before = Application.Current!.RequestedThemeVariant;
        try
        {
            Assert.Equal(Palette.Get(dark: true, AccentColor.Coral), TrayMenuLook.ColorsFor(DarkCoral));
            Assert.Equal(Palette.Get(dark: false, AccentColor.Teal), TrayMenuLook.ColorsFor(LightTeal));

            var system = LightTeal with { Mode = ColorMode.System, Accent = AccentColor.System };
            Application.Current.RequestedThemeVariant = new ThemeVariant("Midnight", ThemeVariant.Dark);
            Assert.Equal(Palette.Get(dark: true, AccentColor.System, LookManager.SystemAccent()), TrayMenuLook.ColorsFor(system));
            Application.Current.RequestedThemeVariant = ThemeVariant.Light;
            Assert.Equal(Palette.Get(dark: false, AccentColor.System, LookManager.SystemAccent()), TrayMenuLook.ColorsFor(system));
        }
        finally
        {
            Application.Current.RequestedThemeVariant = before;
        }
    });

    [Fact]
    public void ColorsFor_NeedsAnAppearance() => Assert.Throws<ArgumentNullException>(() => TrayMenuLook.ColorsFor(null!));

    // Windows 11 的選單：圓角 8、細框線、四周留 4，每一項圓角 4、左右留 12，滑鼠移過去是淡灰底
    [Fact]
    public Task Menu_LooksLikeWindows11() => HeadlessApp.Run(() =>
    {
        var window = MenuWindow();
        new LookManager(window).Apply(LightTeal);
        window.Show();
        window.UpdateLayout();
        var colors = Palette.Get(dark: false, AccentColor.Teal);

        var root = MenuRoot(window);
        Assert.Equal(new CornerRadius(8), root.CornerRadius);
        Assert.Equal(colors.Card, ColorOf(root.Background));
        Assert.Equal(colors.Line, ColorOf(root.BorderBrush));

        var items = window.GetVisualDescendants().OfType<MenuItem>().ToList();
        var open = ItemRoot(items[0]);
        var area = open.TranslatePoint(default, root)!.Value;
        Assert.Equal(5, area.X, 1);
        Assert.Equal(5, area.Y, 1);
        Assert.Equal(new CornerRadius(4), open.CornerRadius);
        Assert.InRange(open.Bounds.Height, 30, 36);
        Assert.Equal(12, open.Padding.Left);
        Assert.InRange(root.Bounds.Width, 160, 400);

        var line = Assert.Single(window.GetVisualDescendants().OfType<Separator>());
        Assert.Equal(colors.Line, ColorOf(line.Background));

        window.MouseMove(new Point(area.X + 20, area.Y + open.Bounds.Height / 2));
        Assert.Equal(ColorOf(window.FindResource("DeskKitSubtleHoverBrush") as IBrush), ColorOf(open.Background));
        window.Close();
    });

    private static Border MenuRoot(Window window) =>
        Assert.Single(window.GetVisualDescendants().OfType<Border>(), b => b.Name == "LayoutRoot");

    private static Border ItemRoot(MenuItem item) =>
        Assert.Single(item.GetVisualDescendants().OfType<Border>(), b => b.Name == "PART_LayoutRoot");

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
}
