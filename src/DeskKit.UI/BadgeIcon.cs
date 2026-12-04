using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace DeskKit.UI;

/// <summary>畫常駐圖示（工作列右邊的小圖示）：有顏色的方塊，中間是白色的圖案，右下角可以加小字，例如未讀的數量。</summary>
/// <remarks>只能在畫面執行緒（UI thread）上使用。</remarks>
public static class BadgeIcon
{
    private const int MaxBadgeLength = 3;

    // Windows 會把圖縮成 16、20、24 或 32 點。用 64 點畫，位置都取 4 的倍數，縮成 16 點時邊緣才會剛好落在整數的點上
    private const int Size = 64;
    private const double Rim = 4;
    private const double BadgeHeight = 36;
    private const double TextHeight = 28;

    /// <summary>
    /// 畫一個 64x64 的圖示，縮小到 16x16 還看得清楚小字。
    /// </summary>
    /// <param name="background">方塊的顏色。圖案是白色的，所以要選夠深的顏色。</param>
    /// <param name="shape">圖案，24x24 的 SVG path。用白色的線畫出來，不會填滿。</param>
    /// <param name="badge">右下角的小字，1 到 3 個字，例如 <c>3</c> 或 <c>9+</c>。null 就不畫。</param>
    /// <returns>畫好的圖。用完由呼叫端 <see cref="Bitmap.Dispose"/>，建立 <c>WindowIcon</c> 之後就可以處理掉。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shape"/> 是 null。</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="shape"/> 不是 SVG path，或 <paramref name="badge"/> 是空字串、超過 3 個字，或畫不出來（例如空白）。
    /// </exception>
    /// <exception cref="InvalidOperationException">不是在畫面執行緒上呼叫。</exception>
    public static Bitmap Draw(Color background, string shape, string? badge)
    {
        Dispatcher.UIThread.VerifyAccess();
        var picture = Parse(shape);
        var text = badge is null ? null : OutlineOf(badge);

        var bitmap = new RenderTargetBitmap(new PixelSize(Size, Size));
        using var canvas = bitmap.CreateDrawingContext();
        var fill = new SolidColorBrush(background);
        canvas.DrawRectangle(fill, null, new RoundedRect(new Rect(0, 0, Size, Size), 14));
        using (canvas.PushTransform(Matrix.CreateScale(2, 2) * Matrix.CreateTranslation(8, 8)))
            canvas.DrawGeometry(null, new Pen(Brushes.White, 2.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), picture);
        if (text is not null)
            DrawBadge(canvas, fill, text);
        return bitmap;
    }

    private static Geometry Parse(string shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        try
        {
            return Geometry.Parse(shape);
        }
        catch (Exception e) when (e is InvalidDataException or FormatException)
        {
            throw new ArgumentException($"圖案不是 SVG path：{shape}", nameof(shape), e);
        }
    }

    private static Geometry OutlineOf(string badge)
    {
        if (new StringInfo(badge).LengthInTextElements is < 1 or > MaxBadgeLength)
            throw new ArgumentException($"小字要是 1 到 {MaxBadgeLength} 個字，多了縮小之後看不清楚，不能是「{badge}」。不要小字就傳 null。", nameof(badge));

        var typeface = new Typeface("Segoe UI, Helvetica Neue, Arial", weight: FontWeight.Bold);
        var text = new FormattedText(badge, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 42, Brushes.Black);
        return text.BuildGeometry(default) is { Bounds: { Width: > 0, Height: > 0 } } outline
            ? outline
            : throw new ArgumentException($"小字「{badge}」畫不出來。", nameof(badge));
    }

    private static void DrawBadge(DrawingContext canvas, IBrush background, Geometry text)
    {
        var letters = text.Bounds;
        var scaleY = Math.Min(1, TextHeight / letters.Height);
        var scaleX = Math.Min(scaleY, (Size - (Rim * 4)) / letters.Width);
        var width = Math.Max(BadgeHeight, (letters.Width * scaleX) + (Rim * 2));
        var area = new Rect(Size - Rim - width, Size - Rim - BadgeHeight, width, BadgeHeight);

        // 先用方塊的顏色蓋掉一圈，圖案的白線才不會和小字的白底連在一起
        canvas.DrawRectangle(background, null, new RoundedRect(area.Inflate(Rim), 14));
        canvas.DrawRectangle(Brushes.White, null, new RoundedRect(area, 12));
        using (canvas.PushTransform(
            Matrix.CreateTranslation(-letters.Center.X, -letters.Center.Y) * Matrix.CreateScale(scaleX, scaleY) *
            Matrix.CreateTranslation(area.Center.X, area.Center.Y)))
            canvas.DrawGeometry(Brushes.Black, null, text);
    }
}
