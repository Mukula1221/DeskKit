using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DeskKit.UI.Tests;

/// <summary>列出畫面上真的看得到的東西，和控制項實際用的筆刷。不能用的（disabled）控制項不算，對比的要求不包含它們。</summary>
internal static class Shown
{
    /// <summary>看得到的文字，包含輸入框裡的。</summary>
    public static IEnumerable<(Control Control, IBrush? Brush)> Texts(Visual root) => Everything(root)
        .Where(v => v is TextBlock { Text.Length: > 0 } or TextPresenter { Text.Length: > 0 } && IsOnScreen(v))
        .Select(v => v is TextBlock block ? ((Control)block, block.Foreground) : ((TextPresenter)v, ((TextPresenter)v).Foreground));

    /// <summary>看得到的小圖案，例如勾勾、開關的圓點、箭頭。</summary>
    public static IEnumerable<(Shape Shape, IBrush? Brush)> Glyphs(Visual root) => Everything(root)
        .OfType<Shape>().Where(s => s is Avalonia.Controls.Shapes.Path or Ellipse && IsOnScreen(s))
        // 有線條的看線條：圓點選項的圈裡面是透明的，按下去才有一點底色
        .Select(s => (s, s is { StrokeThickness: > 0, Stroke: ISolidColorBrush { Color.A: > 0 } } ? s.Stroke : s.Fill));

    /// <summary>控制項用到的所有筆刷，<c>Use</c> 是哪一個屬性。</summary>
    public static IEnumerable<(Visual Visual, string Use, IBrush? Brush)> Brushes(Visual root) => Everything(root)
        // 這個 Border 只有視窗透明時才看得到，平常完全被視窗的底色蓋住，Avalonia 換明暗時也不會更新
        .Where(v => v.Name != "PART_TransparencyFallback")
        .SelectMany(v => BrushesOf(v).Select(b => (v, b.Use, b.Brush)));

    public static string Describe(Visual visual) => string.Join(" > ", visual.GetSelfAndVisualAncestors()
        .OfType<Control>().Where(c => c.Name is not null).Take(3).Reverse().Select(c => $"{c.GetType().Name}#{c.Name}"));

    public static bool IsOnScreen(Visual visual) => visual.IsEffectivelyVisible && Area(visual) is { Width: > 0, Height: > 0 };

    /// <summary>在視窗裡看得到的範圍，被捲動或邊界擋住的部分不算。</summary>
    public static Rect Area(Visual visual) => visual.GetVisualAncestors().Where(v => v.ClipToBounds)
        .Aggregate(WholeArea(visual), (area, clip) => area.Intersect(WholeArea(clip)));

    /// <summary>在視窗裡的範圍，不管有沒有被擋住。</summary>
    public static Rect WholeArea(Visual visual) =>
        new Rect(visual.Bounds.Size).TransformToAABB(visual.TransformToVisual(TopLevel.GetTopLevel(visual)!)!.Value);

    public static double Opacity(Visual visual) => visual.GetSelfAndVisualAncestors().Aggregate(1.0, (sum, v) => sum * v.Opacity);

    /// <summary>筆刷畫在底色上之後，真正看到的顏色。</summary>
    public static Color On(Color background, IBrush? brush, double opacity)
    {
        var solid = Assert.IsAssignableFrom<ISolidColorBrush>(brush);
        var alpha = solid.Color.A / 255.0 * solid.Opacity * opacity;
        return Color.FromRgb(
            Blend(background.R, solid.Color.R), Blend(background.G, solid.Color.G), Blend(background.B, solid.Color.B));

        byte Blend(byte under, byte over) => (byte)Math.Round(under + ((over - under) * alpha));
    }

    private static IEnumerable<Visual> Everything(Visual root)
    {
        if (!root.IsVisible || root.Opacity == 0 || root is InputElement { IsEffectivelyEnabled: false })
            return [];
        return root.GetVisualChildren().SelectMany(Everything).Prepend(root);
    }

    private static IEnumerable<(string Use, IBrush? Brush)> BrushesOf(Visual visual) => visual switch
    {
        Border b => [("Background", b.Background), ("BorderBrush", b.BorderThickness == default ? null : b.BorderBrush)],
        ContentPresenter c => [("Background", c.Background), ("BorderBrush", c.BorderThickness == default ? null : c.BorderBrush)],
        Panel p => [("Background", p.Background)],
        Shape s => [("Fill", s.Fill), ("Stroke", s.StrokeThickness == 0 ? null : s.Stroke)],
        TextBlock { Text.Length: > 0 } t => [("Foreground", t.Foreground), ("Background", t.Background)],
        TextPresenter t =>
        [
            ("Foreground", t.Foreground), ("CaretBrush", t.CaretBrush),
            ("SelectionBrush", t.SelectionBrush), ("SelectionForegroundBrush", t.SelectionForegroundBrush),
        ],
        _ => [],
    };
}
