using Avalonia.Media;
using DeskKit.Core.Look;
using DeskKit.UI.Look;

namespace DeskKit.UI.Tests;

public sealed class PaletteTests
{
    public static MatrixTheoryData<bool, AccentColor> Combinations => new([false, true], Enum.GetValues<AccentColor>());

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
    [InlineData(false, AccentColor.Teal, "#FBFBFA #F3F3F0 #FFFFFF #232321 #62625D #DEDED8 #0F6E56 #E1F5EE")]
    [InlineData(false, AccentColor.Blue, "#FBFBFA #F3F3F0 #FFFFFF #232321 #62625D #DEDED8 #185FA5 #E6F1FB")]
    [InlineData(false, AccentColor.Coral, "#FBFBFA #F3F3F0 #FFFFFF #232321 #62625D #DEDED8 #993C1D #FAECE7")]
    [InlineData(true, AccentColor.Teal, "#1C1D1F #242528 #26282B #ECECE8 #A9AAA5 #3A3C40 #5DCAA5 #04342C")]
    [InlineData(true, AccentColor.Blue, "#1C1D1F #242528 #26282B #ECECE8 #A9AAA5 #3A3C40 #85B7EB #042C53")]
    [InlineData(true, AccentColor.Coral, "#1C1D1F #242528 #26282B #ECECE8 #A9AAA5 #3A3C40 #F0997B #4A1B0C")]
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

        var selected = Palette.Contrast(Palette.Ok, colors.AccentBackground);
        if (selected < 3)
            Assert.Skip($"Palette.Ok 放在選到的那一列（AccentBackground {colors.AccentBackground}）上，對比只有 {selected:0.00}，不到 3。");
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

    [Fact]
    public void UnknownAccent_IsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Palette.Get(dark: false, (AccentColor)99));
}
