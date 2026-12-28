using System.Diagnostics;
using DeskKit.Core.Text;

namespace DeskKit.Core.Tests;

public sealed class PlainTextBlocksTests
{
    // 段落用 ¶ 分開，換行寫成 ⏎，連結寫成 [文字](網址)
    private static string Show(IReadOnlyList<RichBlock> blocks) => string.Join("¶", blocks.Select(b =>
        string.Concat(((RichParagraph)b).Spans.Select(s => s switch
        {
            RichTextSpan t => t.Text,
            RichLink l => $"[{l.Text}]({l.Target.OriginalString})",
            RichLineBreak => "⏎",
            _ => "?",
        }))));

    [Fact]
    public void BlankLines_SplitParagraphs_AndSingleNewLines_AreBreaks() =>
        Assert.Equal("各位好，¶本週進度：⏎- 登入改版", Show(PlainTextBlocks.Parse("各位好，\n\n本週進度：\n- 登入改版")));

    [Fact]
    public void Empty_HasNoBlocks() => Assert.Empty(PlainTextBlocks.Parse("  \n \n"));

    [Theory]
    [InlineData("看 https://example.com/a 這裡", "看 [https://example.com/a](https://example.com/a) 這裡")]
    [InlineData("清單 (https://example.com/checklist)", "清單 ([https://example.com/checklist](https://example.com/checklist))")]
    [InlineData("網址是https://example.com。", "網址是[https://example.com](https://example.com)。")]
    [InlineData("結尾 https://example.com/a.", "結尾 [https://example.com/a](https://example.com/a).")]
    [InlineData("維基 https://example.com/A_(b) 好", "維基 [https://example.com/A_(b)](https://example.com/A_(b)) 好")]
    [InlineData("括號 https://example.com/a(b).)]}!)", "括號 [https://example.com/a(b)](https://example.com/a(b)).)]}!)")]
    [InlineData("括號 https://example.com/((a))) 好", "括號 [https://example.com/((a))](https://example.com/((a)))) 好")]
    [InlineData("<https://example.com>", "<[https://example.com](https://example.com)>")]
    [InlineData("HTTP://EXAMPLE.COM", "[HTTP://EXAMPLE.COM](HTTP://EXAMPLE.COM)")]
    [InlineData("沒加密 http://example.com", "沒加密 [http://example.com](http://example.com)")]
    public void Addresses_BecomeLinks(string text, string expected) => Assert.Equal(expected, Show(PlainTextBlocks.Parse(text)));

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("mailto:a@example.com")]
    [InlineData("file:///C:/a.txt")]
    [InlineData("https://bank.example@evil.example/")]
    [InlineData("abchttps://example.com")]
    [InlineData("https://")]
    public void OtherThings_StayText(string text) => Assert.Equal(text, Show(PlainTextBlocks.Parse(text)));

    [Theory]
    [InlineData("網址：https://example.com/a，好", 3, 21)]
    [InlineData("網址：https://example.com/a，好", 0, 0)]
    [InlineData("看 (https://example.com/a).", 3, 21)]
    [InlineData("abchttps://example.com", 3, 0)]
    [InlineData("好", 1, 0)]
    public void LinkLengthAt_FollowsTheSameRules(string text, int at, int expected) => Assert.Equal(expected, PlainTextBlocks.LinkLengthAt(text, at));

    // 剛好到上限的算，再多一個字就不算，不會只給前面一段
    [Theory]
    [InlineData("https://example.com/a", 21)]
    [InlineData("https://example.com/a 好", 21)]
    [InlineData("https://example.com/ab", 0)]
    [InlineData("https://example.com/a.b", 0)]
    public void LinkLengthAt_LongerThanTheLimit_IsNotALink(string text, int expected) => Assert.Equal(expected, PlainTextBlocks.LinkLengthAt(text, 0, maxLength: 21));

    [Fact]
    public void LinkLengthAt_OutsideTheText_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlainTextBlocks.LinkLengthAt("好", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlainTextBlocks.LinkLengthAt("好", 2));
    }

    // 每退一個字就把整段重數一次的寫法，要好幾十秒
    [Theory]
    [InlineData(')')]
    [InlineData('.')]
    public void ManyTrailingCharacters_AreFast(char trailing)
    {
        var text = "https://example.com/a" + new string(trailing, 500_000);
        var watch = Stopwatch.StartNew();

        var spans = ((RichParagraph)Assert.Single(PlainTextBlocks.Parse(text))).Spans;

        Assert.Equal("https://example.com/a", Assert.IsType<RichLink>(spans[0]).Text);
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void TooManyLinks_AfterTheLimit_StayText()
    {
        var text = string.Join(' ', Enumerable.Range(0, RichLinks.MaxLinks + 1).Select(i => $"https://example.com/{i}"));

        var spans = ((RichParagraph)Assert.Single(PlainTextBlocks.Parse(text))).Spans;

        Assert.Equal(RichLinks.MaxLinks, spans.OfType<RichLink>().Count());
        Assert.EndsWith($"https://example.com/{RichLinks.MaxLinks}", ((RichTextSpan)spans[^1]).Text);
    }

    [Fact]
    public void TooManyParagraphs_AreJoinedIntoTheLastOne()
    {
        var text = string.Join("\n\n", Enumerable.Range(1, PlainTextBlocks.MaxBlocks + 2));

        var blocks = PlainTextBlocks.Parse(text);

        Assert.Equal(PlainTextBlocks.MaxBlocks, blocks.Count);
        Assert.Equal($"{PlainTextBlocks.MaxBlocks}⏎⏎{PlainTextBlocks.MaxBlocks + 1}⏎⏎{PlainTextBlocks.MaxBlocks + 2}", Show([blocks[^1]]));
    }

    [Fact]
    public void LongAddress_StaysText()
    {
        var address = "https://example.com/" + new string('a', RichLinks.MaxTargetLength);

        Assert.Equal(address, Show(PlainTextBlocks.Parse(address)));
    }
}
