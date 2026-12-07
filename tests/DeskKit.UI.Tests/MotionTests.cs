using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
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

        for (var i = 0; i < 4; i++)
        {
            Thread.Sleep(100);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(1, page.Opacity);
        Assert.Equal(0, ((Avalonia.Media.TranslateTransform)page.RenderTransform!).Y);
    });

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
