using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace DeskKit.UI.Tests;

/// <summary>視窗真正畫出來的樣子。顏色從這裡讀，才會包含所有疊在一起的東西。</summary>
internal sealed class Picture
{
    private readonly byte[] _pixels;
    private readonly bool _blueFirst;
    private readonly double _scale;

    private Picture(WriteableBitmap bitmap, double scale)
    {
        using var buffer = bitmap.Lock();
        _scale = scale;
        _blueFirst = buffer.Format == PixelFormat.Bgra8888;
        (Width, Height) = (buffer.Size.Width, buffer.Size.Height);
        _pixels = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
            Marshal.Copy(buffer.Address + (y * buffer.RowBytes), _pixels, y * Width * 4, Width * 4);
    }

    public int Width { get; }

    public int Height { get; }

    public ReadOnlySpan<byte> Pixels => _pixels;

    /// <param name="window">要畫的視窗。</param>
    /// <param name="saveAs">有給的話，同時存成 artifacts/looks/ 底下的這個檔。</param>
    public static Picture Of(Window window, string? saveAs = null)
    {
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("視窗沒有畫出任何東西。");
        if (saveAs is not null)
            frame.Save(Path.Combine(LooksFolder(), saveAs), PngBitmapEncoderOptions.Default);
        return new Picture(frame, window.RenderScaling);
    }

    public Color this[int x, int y]
    {
        get
        {
            var i = ((y * Width) + x) * 4;
            var (first, last) = (_pixels[i], _pixels[i + 2]);
            return _blueFirst ? Color.FromRgb(last, _pixels[i + 1], first) : Color.FromRgb(first, _pixels[i + 1], last);
        }
    }

    /// <summary>範圍裡面出現最多次的顏色。文字的筆畫只佔一小部分，所以文字範圍裡最多的就是底色。</summary>
    public Color MostCommon(Rect area, params Color[] except)
    {
        var counts = new Dictionary<Color, int>();
        foreach (var (x, y) in Points(area))
        {
            var color = this[x, y];
            if (!except.Contains(color))
                counts[color] = counts.GetValueOrDefault(color) + 1;
        }

        Assert.True(counts.Count > 0, $"{area} 裡面沒有東西可以看。");
        return counts.MaxBy(c => c.Value).Key;
    }

    public IEnumerable<(int X, int Y)> Points(Rect area)
    {
        var left = Math.Max(0, (int)Math.Ceiling(area.Left * _scale));
        var top = Math.Max(0, (int)Math.Ceiling(area.Top * _scale));
        var right = Math.Min(Width, (int)Math.Floor(area.Right * _scale));
        var bottom = Math.Min(Height, (int)Math.Floor(area.Bottom * _scale));
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
                yield return (x, y);
        }
    }

    private static string LooksFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "DeskKit.slnx")))
            folder = folder.Parent ?? throw new DirectoryNotFoundException("找不到 DeskKit.slnx，無法定位 repo 根目錄。");
        return Directory.CreateDirectory(Path.Combine(folder.FullName, "artifacts", "looks")).FullName;
    }
}
