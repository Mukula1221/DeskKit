using Avalonia.Media;
using DeskKit.Core.Look;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class PaletteTests
{
    public static MatrixTheoryData<bool, AccentColor> Combinations => new([false, true], Enum.GetValues<AccentColor>());

    // Windows 可以選的主題色裡，最淺、最深、最鮮豔的幾個，加上預設的藍
    public static MatrixTheoryData<bool, string> SystemColors =>
        new([false, true], ["#0078D4", "#FFB900", "#FFFFFF", "#000000", "#E81123", "#00CC6A", "#744DA9", "#C30052", "#2D7D9A", "#FCE100"]);

    [Theory]
    [MemberData(nameof(Combinations))]
    public void EveryCombination_IsReadable(bool dark, AccentColor accent)
    {
        var colors = Palette.Get(dark, accent);

        // 有焦點的那一列，底色是 AccentBackground
        foreach (var background in new[] { colors.Background, colors.Panel, colors.Card, colors.AccentBackground })
        {
            Assert.InRange(Palette.Contrast(colors.Text, background), 4.5, 21);
            Assert.InRange(Palette.Contrast(colors.Subtle, background), 4.5, 21);
            Assert.InRange(Palette.Contrast(colors.Accent, background), 4.5, 21);
            Assert.InRange(Palette.Contrast(Palette.Problem(dark), background), 4.5, 21);
        }
    }

    // 背景、側邊欄、卡片、主要文字、次要文字、線條、主題色、主題色的底色，照設計文件「外觀」的表
    [Theory]
    [InlineData(false, AccentColor.Teal, "#F9F9F9 #F3F3F3 #FFFFFF #1B1B1B #5E5E5E #E5E5E5 #0F6E56 #E1F5EE")]
    [InlineData(false, AccentColor.Blue, "#F9F9F9 #F3F3F3 #FFFFFF #1B1B1B #5E5E5E #E5E5E5 #005FB8 #E6F1FB")]
    [InlineData(false, AccentColor.Coral, "#F9F9F9 #F3F3F3 #FFFFFF #1B1B1B #5E5E5E #E5E5E5 #993C1D #FAECE7")]
    [InlineData(true, AccentColor.Teal, "#272727 #202020 #2D2D2D #FFFFFF #B4B4B4 #3D3D3D #5DCAA5 #04342C")]
    [InlineData(true, AccentColor.Blue, "#272727 #202020 #2D2D2D #FFFFFF #B4B4B4 #3D3D3D #60CDFF #042C53")]
    [InlineData(true, AccentColor.Coral, "#272727 #202020 #2D2D2D #FFFFFF #B4B4B4 #3D3D3D #F0997B #4A1B0C")]
    [InlineData(false, AccentColor.Purple, "#F9F9F9 #F3F3F3 #FFFFFF #1B1B1B #5E5E5E #E5E5E5 #744DA9 #F3EEFB")]
    [InlineData(true, AccentColor.Purple, "#272727 #202020 #2D2D2D #FFFFFF #B4B4B4 #3D3D3D #C5A3F5 #2E1A47")]
    public void Colors_AreTheOnesInTheDesign(bool dark, AccentColor accent, string expected)
    {
        var c = expected.Split(' ').Select(Color.Parse).ToArray();

        Assert.Equal(new PaletteColors(c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7]), Palette.Get(dark, accent));
    }

    [Fact]
    public void Ok_DoesNotDependOnTheAccent() => Assert.Equal(Color.Parse("#1D9E75"), Palette.Ok);

    // 「正常」的狀態圖示是 Ok 色。圖示放在視窗、側邊欄或卡片上，選到或滑鼠移過去的那一列是 AccentBackground。圖示的對比至少要 3
    [Theory]
    [MemberData(nameof(Combinations))]
    public void Ok_IsVisibleAsAnIcon(bool dark, AccentColor accent)
    {
        var colors = Palette.Get(dark, accent);
        foreach (var background in new[] { colors.Background, colors.Panel, colors.Card })
            Assert.InRange(Palette.Contrast(Palette.Ok, background), 3, 21);

        // 淺色主題選到的那一列只有約 2.94 到 2.98，使用者在 2026-12-06 同意這裡的下限放寬到 2.9
        var floor = dark ? 3 : 2.9;
        Assert.InRange(Palette.Contrast(Palette.Ok, colors.AccentBackground), floor, 21);
    }

    [Fact]
    public void Problem_DoesNotLookLikeAnotherColor()
    {
        foreach (var (dark, accent) in from d in new[] { false, true } from a in Enum.GetValues<AccentColor>() select (d, a))
        {
            var (problem, colors) = (Palette.Problem(dark), Palette.Get(dark, accent));
            foreach (var other in new[] { colors.Text, colors.Subtle, colors.Accent, Palette.Ok })
                Assert.True(Math.Abs(problem.R - other.R) + Math.Abs(problem.G - other.G) + Math.Abs(problem.B - other.B) >= 40, $"{problem} 和 {other} 太像。");
        }
    }

    [Fact]
    public void Contrast_FollowsWcag()
    {
        Assert.Equal(21, Palette.Contrast(Colors.Black, Colors.White), 2);
        Assert.Equal(21, Palette.Contrast(Colors.White, Colors.Black), 2);
        Assert.Equal(1, Palette.Contrast(Colors.Teal, Colors.Teal), 2);
        Assert.Equal(4.54, Palette.Contrast(Color.Parse("#767676"), Colors.White), 2);
    }

    [Theory]
    [MemberData(nameof(SystemColors))]
    public void SystemAccent_IsAlwaysReadable(bool dark, string system)
    {
        var colors = Palette.Get(dark, AccentColor.System, Color.Parse(system));

        foreach (var background in new[] { colors.Background, colors.Panel, colors.Card, colors.AccentBackground })
        {
            Assert.InRange(Palette.Contrast(colors.Text, background), 4.5, 21);
            Assert.InRange(Palette.Contrast(colors.Subtle, background), 4.5, 21);
            Assert.InRange(Palette.Contrast(colors.Accent, background), 4.5, 21);
            Assert.InRange(Palette.Contrast(Palette.Problem(dark), background), 4.5, 21);
        }

        Assert.InRange(Palette.Contrast(Palette.Ok, colors.AccentBackground), dark ? 3 : 2.9, 21);
    }

    [Fact]
    public void SystemAccent_KeepsAReadableColorAsItIs()
    {
        var blue = Color.Parse("#005FB8");

        Assert.Equal(blue, Palette.Get(dark: false, AccentColor.System, blue).Accent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SystemAccent_FallsBackToBlue_WhenWindowsDoesNotSay(bool dark) =>
        Assert.Equal(Palette.Get(dark, AccentColor.Blue), Palette.Get(dark, AccentColor.System));

    // 外面給的顏色，例如每個插件自己的。五個常見網站的顏色，加上最淺、最深的
    public static MatrixTheoryData<bool, string> OutsideColors =>
        new([false, true], ["#8250DF", "#E24329", "#0052CC", "#B45309", "#1E325C", "#FFFF00", "#FFFFFF", "#000000", "#40FF0000"]);

    [Theory]
    [MemberData(nameof(OutsideColors))]
    public void WithAccent_IsReadable_AndKeepsTheOtherColors(bool dark, string outside)
    {
        var colors = Palette.Get(dark, AccentColor.Teal);

        var result = Palette.WithAccent(colors, Color.Parse(outside));

        foreach (var background in new[] { result.Background, result.Panel, result.Card, result.AccentBackground })
            Assert.InRange(Palette.Contrast(result.Accent, background), 4.5, 21);
        Assert.Equal((255, 255), (result.Accent.A, result.AccentBackground.A));
        Assert.Equal(colors, result with { Accent = colors.Accent, AccentBackground = colors.AccentBackground });
    }

    // 調整之後還是要分得出是誰的顏色
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithAccent_KeepsDifferentColorsApart(bool dark)
    {
        var results = new[] { "#8250DF", "#E24329", "#0052CC", "#B45309", "#1E325C" }.Select(c => Palette.WithAccent(Palette.Get(dark, AccentColor.Teal), Color.Parse(c)).Accent).ToList();

        foreach (var (a, b) in from i in Enumerable.Range(0, results.Count) from j in Enumerable.Range(0, i) select (results[i], results[j]))
            Assert.True(Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) >= 40, $"{a} 和 {b} 太像。");
    }

    [Fact]
    public void UnknownAccent_IsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Palette.Get(dark: false, (AccentColor)99));
}
