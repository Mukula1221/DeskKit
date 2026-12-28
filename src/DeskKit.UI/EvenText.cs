using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.TextFormatting;

namespace DeskKit.UI;

/// <summary>畫排好的文字，粗體字的每一筆粗細都均勻。標題的 <see cref="EvenTextBlock"/> 和內文的 <see cref="LinkText"/> 共用。</summary>
/// <remarks>
/// 微軟正黑體的粗體用灰階平滑畫的時候，Windows 會把每一筆湊成整數像素。同一行裡有的字湊成 2 點，有的湊成 1 點，
/// 1 點的那幾個字看起來像缺了像素。這裡把字當成圖形畫，不湊整數。
/// 一般粗細和很小的粗體，每一筆本來就都是 1 點，湊整數反而清楚，所以照 Avalonia 原本的方式畫。其他作業系統不會湊整數，也照原本的方式畫。
/// 有底線、刪除線或文字底色的字，和 emoji，也照原本的方式畫。
/// </remarks>
internal static class EvenText
{
    // 螢幕上的像素。小於這個大小的粗體，每一筆都剛好湊成 1 點
    private const double SmallestSize = 16;

    private static readonly OpenTypeTag ColorTable = OpenTypeTag.Parse("COLR");

    /// <summary>裡面有要自己畫的粗體字。沒有的話用 Avalonia 原本的方式畫就好。</summary>
    public static bool IsNeeded(TextLayout layout, double scaling) =>
        OperatingSystem.IsWindows() && layout.TextLines.Any(line => line.TextRuns.Any(run => run is ShapedTextRun shaped && IsBold(shaped, scaling)));

    /// <summary>畫每一行。位置和 <see cref="TextLayout.Draw"/> 一樣。</summary>
    public static void Draw(DrawingContext context, TextLayout layout, Point origin, double scaling)
    {
        var top = origin.Y;
        foreach (var line in layout.TextLines)
        {
            // 基線對齊整數的像素，和 Windows 畫字一樣。不對齊的話，同一個標題換個位置，深淺就不一樣
            var baseline = Math.Round((top + line.Baseline) * scaling) / scaling;
            var left = origin.X + line.Start;
            foreach (var run in line.TextRuns.OfType<DrawableTextRun>())
            {
                if (run is ShapedTextRun shaped && IsBold(shaped, scaling) && HasOutlineOnly(shaped))
                    DrawOutline(context, shaped, new Point(left, baseline));
                else
                    run.Draw(context, new Point(left, top + line.Baseline - run.Baseline));
                left += run.Size.Width;
            }

            top += line.Height;
        }
    }

    private static bool IsBold(ShapedTextRun run, double scaling) =>
        run.Properties.Typeface.Weight >= FontWeight.SemiBold && run.Properties.FontRenderingEmSize * scaling >= SmallestSize;

    // emoji 的外框是單色的，當成圖形畫會不見顏色。底線和文字底色也只有原本的方式會畫
    private static bool HasOutlineOnly(ShapedTextRun run) =>
        run.Properties is { TextDecorations: null, BackgroundBrush: null } && !run.GlyphRun.GlyphTypeface.PlatformTypeface.TryGetTable(ColorTable, out _);

    private static void DrawOutline(DrawingContext context, ShapedTextRun run, Point baseline)
    {
        // 空白沒有外框
        if (run.Properties.ForegroundBrush is not { } brush || run.GlyphRun.BuildGeometry() is not { } outline)
            return;

        using (context.PushTransform(Matrix.CreateTranslation(baseline - run.GlyphRun.BaselineOrigin)))
            context.DrawGeometry(brush, null, outline);
    }
}
