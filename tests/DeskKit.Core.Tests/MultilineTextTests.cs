using DeskKit.Core.Text;

namespace DeskKit.Core.Tests;

public sealed class MultilineTextTests
{
    [Theory]
    [InlineData("一\r\n二", "一\n二")]
    [InlineData("一\r二", "一\n二")]
    [InlineData("一\u2028二\u2029三\u0085四", "一\n二\n三\n四")]
    public void LineBreaks_BecomeNewLines(string text, string expected) => Assert.Equal(expected, MultilineText.Clean(text, 100).Text);

    [Fact]
    public void ControlCharacters_AreRemoved_ButTabsStay() =>
        Assert.Equal("a\tb c", MultilineText.Clean("a\tb\u0007 \u0000c", 100).Text);

    [Fact]
    public void DirectionAndInvisibleCharacters_AreRemoved() =>
        Assert.Equal("photogpj.exe 零寬", MultilineText.Clean("photo\u202Egpj.exe 零\u200B寬\uFEFF", 100).Text);

    [Fact]
    public void Joiners_AreKept_TwoAtMost() =>
        Assert.Equal("a\u200D\u200Cb", MultilineText.Clean("a\u200D\u200C\u200D\u200D\u200Db", 100).Text);

    [Fact]
    public void Spaces_AreKept_ForIndentation() =>
        Assert.Equal("- 一\n    - 二", MultilineText.Clean("- 一\n    - 二", 100).Text);

    [Fact]
    public void TrailingSpaces_OnEachLine_AreRemoved() =>
        Assert.Equal("一\n二", MultilineText.Clean("一   \t\n二\u3000", 100).Text);

    [Theory]
    [InlineData("一\n\n二", "一\n\n二")]
    [InlineData("一\n\n\n二", "一\n\n\n二")]
    [InlineData("一\n\n\n\n二", "一\n\n二")]
    [InlineData("一\n \n\t\n  \n\n二", "一\n\n二")]
    [InlineData("\n\n  一\n\n", "  一")]
    public void BlankLines_ThreeOrMore_BecomeOne(string text, string expected) => Assert.Equal(expected, MultilineText.Clean(text, 100).Text);

    [Fact]
    public void LongText_IsTruncated_WithoutSplittingEmoji()
    {
        var family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";
        var cleaned = MultilineText.Clean("abc" + family + "def", 5);

        Assert.Equal("abc", cleaned.Text);
        Assert.True(cleaned.IsTruncated);
    }

    [Fact]
    public void ShortText_IsNotTruncated()
    {
        var cleaned = MultilineText.Clean("剛好五個字", 5);

        Assert.Equal("剛好五個字", cleaned.Text);
        Assert.False(cleaned.IsTruncated);
    }

    [Fact]
    public void HugeText_StopsEarly_AndSaysItIsTruncated()
    {
        var cleaned = MultilineText.Clean(new string('字', 5_000_000), 20_000);

        Assert.Equal(20_000, cleaned.Text.Length);
        Assert.True(cleaned.IsTruncated);
    }

    [Fact]
    public void BrokenSurrogate_BecomesReplacementCharacter() =>
        Assert.Equal("a\uFFFDb", MultilineText.Clean("a\uD800b", 100).Text);

    [Fact]
    public void Null_Throws() => Assert.Throws<ArgumentNullException>(() => MultilineText.Clean(null!, 10));
}
