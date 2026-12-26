using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace DeskKit.UI;

/// <summary>畫 macOS 選單列的圖示：黑色的線條，底是透明的，右邊可以加小字，例如未讀的數量。</summary>
/// <remarks>
/// <para>要用 <c>MacOSProperties.SetIsTemplateIcon(圖示, true)</c> 設成 template，macOS 才會照選單列的深淺換成黑色或白色。</para>
/// <para>只能在畫面執行緒（UI thread）上使用。Windows 的常駐圖示用 <see cref="BadgeIcon"/>。</para>
/// </remarks>
public static class MenuBarIcon
{
    // 選單列上高 18 點。畫 4 倍大，Retina 螢幕剛好縮一半，線條才不會糊
    private const int Height = 72;
    private const double ShapeScale = Height / 24.0;
    private const double Gap = 2;
    private const double FontSize = 48;

    /// <summary>畫一個高 72 點的圖示，有小字的話寬度跟著字變。</summary>
    /// <param name="shape">圖案，24x24 的 SVG path。用線畫出來，不會填滿。</param>
    /// <param name="text">圖案右邊的小字，例如 <c>3</c>。null 就不畫。</param>
    /// <returns>畫好的圖。用完由呼叫端 <see cref="Bitmap.Dispose"/>，建立 <c>WindowIcon</c> 之後就可以處理掉。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shape"/> 是 null。</exception>
    /// <exception cref="ArgumentException"><paramref name="shape"/> 不是 SVG path，或 <paramref name="text"/> 是空的或只有空白。</exception>
    /// <exception cref="InvalidOperationException">不是在畫面執行緒上呼叫。</exception>
    public static Bitmap Draw(string shape, string? text)
    {
        Dispatcher.UIThread.VerifyAccess();
        if (text is not null) ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var picture = SvgPath.Parse(shape, nameof(shape));

        var typeface = new Typeface("Helvetica Neue, Segoe UI, Arial", weight: FontWeight.Medium);
        var letters = text is null ? null : new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, FontSize, Brushes.Black);
        var width = letters is null ? Height : Height + Gap + letters.WidthIncludingTrailingWhitespace + Gap;

        var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(width), Height));
        using var canvas = bitmap.CreateDrawingContext();
        using (canvas.PushTransform(Matrix.CreateScale(ShapeScale, ShapeScale)))
            canvas.DrawGeometry(null, new Pen(Brushes.Black, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), picture);

        // 畫成形狀，不當成文字畫：文字會為了螢幕多加一圈有顏色的邊
        if (letters?.BuildGeometry(new Point(Height + Gap, (Height - letters.Height) / 2)) is { } outline) canvas.DrawGeometry(Brushes.Black, null, outline);
        return bitmap;
    }
}
