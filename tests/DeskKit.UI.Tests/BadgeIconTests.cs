using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class BadgeIconTests
{
    private const string Bell = "M6 17V11a6 6 0 0 1 12 0v6l2 2H4z M10 21.5h4";

    private static readonly Color Green = Color.Parse("#0F6E56");

    // Windows 工作列的圖示：螢幕縮放 100%、125%、150%、200%
    private static readonly int[] TraySizes = [16, 20, 24, 32];

    [Fact]
    public Task Badge_IsReadable_AndDiffersFromNoBadge() => HeadlessApp.Run(() =>
    {
        foreach (var (name, badge) in new[] { ("none", null), ("3", "3"), ("9plus", "9+"), ("99plus", "99+") })
        {
            using var icon = BadgeIcon.Draw(Green, Bell, badge);
            icon.Save(Path.Combine(Repo.LooksFolder, $"badge-{name}.png"), PngBitmapEncoderOptions.Default);
        }

        SaveSheet("badge-sizes.png", [null, "3", "8", "9+", "99+", "!"]);

        var plain = TraySizes.ToDictionary(size => size, size => Pixels(null, size));
        foreach (var badge in new[] { "3", "9+", "99+", "!" })
        {
            foreach (var size in TraySizes)
            {
                var pixels = Pixels(badge, size);

                var changed = Enumerable.Range(0, size * size).Where(i => pixels[i] != plain[size][i]).ToList();
                Assert.True(changed.Count >= size * size / 5, $"{badge}，{size} 點：小字只改變了 {changed.Count} 個點。");

                // 左上角還看得出是哪一個圖示
                Assert.DoesNotContain(changed, i => i % size < size / 2 && i / size < size / 4);

                // 字和底色都至少有幾個點沒有混在一起，對比才夠
                var colors = changed.Select(i => pixels[i]).ToList();
                Assert.True(colors.Count(c => Palette.Contrast(c, Colors.White) >= 7) >= size / 8, $"{badge}，{size} 點：看不到夠深的字。");
                Assert.True(colors.Count(c => Palette.Contrast(c, Colors.White) <= 1.2) >= size / 4, $"{badge}，{size} 點：看不到小字的底色。");
            }
        }
    });

    [Fact]
    public Task EveryDigit_LooksDifferent_InTheSmallestIcon() => HeadlessApp.Run(() =>
    {
        SaveSheet("badge-digits.png", [.. Enumerable.Range(0, 10).Select(d => $"{d}")]);
        var digits = Enumerable.Range(0, 10).Select(d => Pixels($"{d}", 16)).ToList();

        foreach (var (a, b) in from a in Enumerable.Range(0, 10) from b in Enumerable.Range(0, a) select (a, b))
        {
            var different = Enumerable.Range(0, 256).Count(i => Palette.Contrast(digits[a][i], digits[b][i]) >= 1.5);
            Assert.True(different >= 4, $"{a} 和 {b} 縮小之後只有 {different} 個點不一樣，分不出來。");
        }
    });

    [Fact]
    public Task BackgroundAndShape_AreUsed() => HeadlessApp.Run(() =>
    {
        using var green = BadgeIcon.Draw(Green, Bell, null);
        using var blue = BadgeIcon.Draw(Colors.Blue, Bell, null);
        using var line = BadgeIcon.Draw(Green, "M4 12h16", null);

        Assert.Equal(new PixelSize(64, 64), green.PixelSize);
        var (first, second, third) = (Read(green), Read(blue), Read(line));
        Assert.Contains(Green, first);
        Assert.Contains(Colors.White, first);
        Assert.Contains(Colors.Blue, second);
        Assert.DoesNotContain(Green, second);
        Assert.NotEqual(first, third);
    });

    [Theory]
    [InlineData("")]
    [InlineData("100+")]
    [InlineData("1234")]
    [InlineData("😀😀😀😀")]
    public Task BadgeOfTheWrongLength_IsRejected(string badge) => HeadlessApp.Run(() =>
    {
        var error = Assert.Throws<ArgumentException>(() => BadgeIcon.Draw(Green, Bell, badge));

        Assert.Contains("1 到 3 個字", error.Message);
        Assert.Equal("badge", error.ParamName);
    });

    [Fact]
    public Task BadgeThatCannotBeSeen_IsRejected() => HeadlessApp.Run(() =>
        Assert.Equal("badge", Assert.Throws<ArgumentException>(() => BadgeIcon.Draw(Green, Bell, " ")).ParamName));

    [Fact]
    public Task InvalidShape_IsRejected() => HeadlessApp.Run(() =>
    {
        Assert.Throws<ArgumentNullException>(() => BadgeIcon.Draw(Green, null!, null));
        var error = Assert.Throws<ArgumentException>(() => BadgeIcon.Draw(Green, "這不是路徑", null));
        Assert.Equal("shape", error.ParamName);
    });

    [Fact]
    public Task Badge_CanBeUsedAsATrayIcon() => HeadlessApp.Run(() =>
    {
        // 常駐圖示建立之後，圖就可以放掉
        using var icon = BadgeIcon.Draw(Green, Bell, "3");
        Assert.NotNull(new WindowIcon(icon));
    });

    [Fact]
    public Task OtherThreads_AreRejected() => HeadlessApp.RunAsync(() =>
        Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(() => BadgeIcon.Draw(Green, Bell, "3"))));

    private static Color[] Pixels(string? badge, int size)
    {
        // 照 Windows 的方式：先存成 PNG，再縮小
        using var icon = BadgeIcon.Draw(Green, Bell, badge);
        using var png = new MemoryStream();
        icon.Save(png, PngBitmapEncoderOptions.Default);
        png.Position = 0;
        using var loaded = new Bitmap(png);
        using var small = loaded.CreateScaledBitmap(new PixelSize(size, size), BitmapInterpolationMode.HighQuality);
        return Read(small);
    }

    private static Color[] Read(Bitmap bitmap)
    {
        var (width, height) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        using var copy = new WriteableBitmap(bitmap.PixelSize, bitmap.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = copy.Lock();
        bitmap.CopyPixels(buffer);
        var bytes = new byte[buffer.RowBytes * height];
        Marshal.Copy(buffer.Address, bytes, 0, bytes.Length);
        return
        [
            .. from y in Enumerable.Range(0, height)
               from x in Enumerable.Range(0, width)
               let i = (y * buffer.RowBytes) + (x * 4)
               select Color.FromArgb(bytes[i + 3], bytes[i + 2], bytes[i + 1], bytes[i]),
        ];
    }

    // 每一種大小都放大 8 倍，才看得到每一個點
    private static void SaveSheet(string file, string?[] badges)
    {
        const int cell = (32 * 8) + 16;
        using var sheet = new RenderTargetBitmap(new PixelSize(badges.Length * cell, TraySizes.Length * cell));
        using (var canvas = sheet.CreateDrawingContext())
        {
            for (var row = 0; row < TraySizes.Length; row++)
            {
                // 上面兩列是淺色的工作列，下面兩列是深色的
                canvas.FillRectangle(new SolidColorBrush(row < 2 ? Color.Parse("#EEEEEE") : Color.Parse("#202020")), new Rect(0, row * cell, sheet.PixelSize.Width, cell));
                for (var column = 0; column < badges.Length; column++)
                {
                    var size = TraySizes[row];
                    var pixels = Pixels(badges[column], size);
                    for (var i = 0; i < pixels.Length; i++)
                    {
                        var at = new Rect((column * cell) + 8 + (i % size * 8), (row * cell) + 8 + (i / size * 8), 8, 8);
                        canvas.FillRectangle(new SolidColorBrush(pixels[i]), at);
                    }
                }
            }
        }

        sheet.Save(Path.Combine(Repo.LooksFolder, file), PngBitmapEncoderOptions.Default);
    }
}
