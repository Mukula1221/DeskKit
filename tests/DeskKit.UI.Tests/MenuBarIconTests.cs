using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace DeskKit.UI.Tests;

public sealed class MenuBarIconTests
{
    private const string Bell = "M6 17V11a6 6 0 0 1 12 0v6l2 2H4z M10 21.5h4";

    // macOS 只看透明度，再填上黑色或白色。圖裡有別的顏色的話，畫得到但看不出是什麼
    [Fact]
    public Task Icon_IsOnlyBlackLines_OnATransparentBackground() => HeadlessApp.Run(() =>
    {
        using var icon = MenuBarIcon.Draw(Bell, "12");
        Repo.SaveLook(icon, "menu-bar-12.png");

        var pixels = Pixels(icon);
        Assert.All(pixels, p => Assert.True((p.R | p.G | p.B) == 0, $"不是黑色：{p}"));
        Assert.Contains(pixels, p => p.A == 255);
        Assert.True(pixels.Count(p => p.A == 0) > pixels.Length / 2, "底不是透明的");
    });

    [Fact]
    public Task Text_IsBesideTheShape_AndLeavesTheShapeAlone() => HeadlessApp.Run(() =>
    {
        using var plain = MenuBarIcon.Draw(Bell, null);
        using var three = MenuBarIcon.Draw(Bell, "3");
        using var many = MenuBarIcon.Draw(Bell, "99+");
        Repo.SaveLook(plain, "menu-bar-none.png");
        Repo.SaveLook(three, "menu-bar-3.png");
        Repo.SaveLook(many, "menu-bar-99plus.png");

        Assert.Equal(new PixelSize(72, 72), plain.PixelSize);
        Assert.All([three, many], icon => Assert.Equal(72, icon.PixelSize.Height));
        Assert.True(plain.PixelSize.Width < three.PixelSize.Width && three.PixelSize.Width < many.PixelSize.Width);

        var shape = Pixels(plain);
        var withText = Pixels(three);
        var width = three.PixelSize.Width;
        Assert.All(Enumerable.Range(0, 72 * 72), i => Assert.Equal(shape[i], withText[(i / 72 * width) + (i % 72)]));
        Assert.Contains(Enumerable.Range(0, 72 * width), i => i % width >= 72 && withText[i].A == 255);
    });

    [Fact]
    public Task WrongArguments_Throw() => HeadlessApp.Run(() =>
    {
        Assert.Throws<ArgumentNullException>("shape", () => MenuBarIcon.Draw(null!, null));
        Assert.Throws<ArgumentException>("shape", () => MenuBarIcon.Draw("不是 path", null));
        Assert.Throws<ArgumentException>("text", () => MenuBarIcon.Draw(Bell, ""));
        Assert.Throws<ArgumentException>("text", () => MenuBarIcon.Draw(Bell, " "));
    });

    private static (byte B, byte G, byte R, byte A)[] Pixels(Bitmap icon)
    {
        var size = icon.PixelSize;
        var bytes = new byte[size.Width * size.Height * 4];
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            icon.CopyPixels(new PixelRect(size), pinned.AddrOfPinnedObject(), bytes.Length, size.Width * 4);
        }
        finally
        {
            pinned.Free();
        }

        return [.. bytes.Chunk(4).Select(p => (p[0], p[1], p[2], p[3]))];
    }
}
