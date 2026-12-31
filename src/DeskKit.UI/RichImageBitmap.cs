using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DeskKit.Core.Text;

namespace DeskKit.UI;

/// <summary>把 <see cref="RichImage"/> 的像素變成 Avalonia 畫得出來的點陣圖，例如使用者按了圖片之後放大顯示。</summary>
public static class RichImageBitmap
{
    /// <summary>建立點陣圖，用完要 Dispose。任何執行緒都可以呼叫。</summary>
    /// <param name="image">圖片。</param>
    /// <returns>點陣圖。寬高和像素的長度對不起來時是 null。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> 是 null。</exception>
    public static WriteableBitmap? Create(RichImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!IsValid(image)) return null;

        var bitmap = new WriteableBitmap(new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var buffer = bitmap.Lock();
        var row = image.Width * 4;
        var pixels = image.Pixels.ToArray();

        // 點陣圖每一列後面可能有空的 bytes，所以一列一列複製
        for (var y = 0; y < image.Height; y++) Marshal.Copy(pixels, y * row, buffer.Address + (y * buffer.RowBytes), row);
        return bitmap;
    }

    internal static bool IsValid(RichImage image) =>
        image is { Width: > 0, Height: > 0 } && (long)image.Width * image.Height * 4 == image.Pixels.Length;
}
