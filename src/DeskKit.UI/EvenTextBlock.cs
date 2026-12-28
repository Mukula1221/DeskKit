using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Media.TextFormatting;

namespace DeskKit.UI;

/// <summary>
/// 粗體字用的 <see cref="TextBlock"/>，每一筆的粗細都均勻。用法和樣式都和 <see cref="TextBlock"/> 一樣，
/// 例如 <c>&lt;ui:EvenTextBlock Classes="heading" Text="設定" /&gt;</c>。只能在畫面執行緒使用。
/// </summary>
/// <remarks>
/// 微軟正黑體的粗體用灰階平滑畫的時候，Windows 會把每一筆湊成整數像素。同一行裡有的字湊成 2 點，有的湊成 1 點，
/// 1 點的那幾個字看起來像缺了像素。這裡把字當成圖形畫，不湊整數。
/// 一般粗細和很小的粗體，每一筆本來就都是 1 點，湊整數反而清楚，所以照 <see cref="TextBlock"/> 的方式畫。其他作業系統不會湊整數，也照原本的方式畫。
/// 有底線、刪除線或文字底色的字，和 emoji，也照原本的方式畫。
/// </remarks>
public sealed class EvenTextBlock : TextBlock
{
    // 螢幕上的像素。小於這個大小的粗體，每一筆都剛好湊成 1 點
    private const double SmallestSize = 16;

    private static readonly OpenTypeTag ColorTable = OpenTypeTag.Parse("COLR");

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(TextBlock);

    /// <inheritdoc />
    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        if (!OperatingSystem.IsWindows() || FontWeight < FontWeight.SemiBold || FontSize * scaling < SmallestSize)
        {
            base.RenderTextLayout(context, origin);
            return;
        }

        var top = origin.Y;
        foreach (var line in TextLayout.TextLines)
        {
            // 基線對齊整數的像素，和 Windows 畫字一樣。不對齊的話，同一個標題換個位置，深淺就不一樣
            var baseline = Math.Round((top + line.Baseline) * scaling) / scaling;
            var left = origin.X + line.Start;
            foreach (var run in line.TextRuns.OfType<DrawableTextRun>())
            {
                if (run is ShapedTextRun shaped && HasOutlineOnly(shaped))
                    DrawOutline(context, shaped, new Point(left, baseline));
                else
                    run.Draw(context, new Point(left, top + line.Baseline - run.Baseline));
                left += run.Size.Width;
            }

            top += line.Height;
        }
    }

    private static void DrawOutline(DrawingContext context, ShapedTextRun run, Point baseline)
    {
        // 空白沒有外框
        if (run.Properties.ForegroundBrush is not { } brush || run.GlyphRun.BuildGeometry() is not { } outline)
            return;

        using (context.PushTransform(Matrix.CreateTranslation(baseline - run.GlyphRun.BaselineOrigin)))
            context.DrawGeometry(brush, null, outline);
    }

    // emoji 的外框是單色的，當成圖形畫會不見顏色。底線和文字底色也只有原本的方式會畫
    private static bool HasOutlineOnly(ShapedTextRun run) =>
        run.Properties is { TextDecorations: null, BackgroundBrush: null } && !run.GlyphRun.GlyphTypeface.PlatformTypeface.TryGetTable(ColorTable, out _);
}
