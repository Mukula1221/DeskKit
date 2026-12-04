using System.Diagnostics;
using System.Globalization;
using DeskKit.Core.Text;

namespace DeskKit.Core.Tests;

public sealed class DisplayTextTests
{
    private const string Family = "👩‍👩‍👧";

    [Fact]
    public void Clean_RemovesControlAndDirectionCharacters() =>
        Assert.Equal("agpj.exe", DisplayText.Clean("a\u202Egpj.exe\u0007", 100));

    [Fact]
    public void Clean_RemovesEveryControlAndDirectionCharacter()
    {
        var controls = Enumerable.Range(0, 0x20).Concat(Enumerable.Range(0x7F, 0x21)).Except([0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x85]);
        int[] directions = [0x061C, 0x200E, 0x200F, 0x202A, 0x202B, 0x202C, 0x202D, 0x202E, 0x2066, 0x2067, 0x2068, 0x2069];

        Assert.All(controls.Concat(directions), c => Assert.Equal("ab", DisplayText.Clean($"a{(char)c}b", 100)));
    }

    [Theory]
    [InlineData("a\rb", "a b")]
    [InlineData("a\nb", "a b")]
    [InlineData("a\r\nb", "a b")]
    [InlineData("a\n\rb", "a  b")]
    [InlineData("a\r\n\r\nb", "a  b")]
    [InlineData("a\u000Bb", "a b")]
    [InlineData("a\u000Cb", "a b")]
    [InlineData("a\u0085b", "a b")]
    [InlineData("a\u2028b", "a b")]
    [InlineData("a\u2029b", "a b")]
    [InlineData("a\tb", "a b")]
    public void Clean_TurnsLineBreaksAndTabsIntoSpaces(string text, string expected) =>
        Assert.Equal(expected, DisplayText.Clean(text, 100));

    [Fact]
    public void Clean_DoesNotCutAnEmojiInHalf()
    {
        // 👩‍👩‍👧 是一個 emoji，用五個 code point 組成，總共 8 個 UTF-16 單位
        Assert.Equal(8, Family.Length);

        Assert.Equal($"a{Family}", DisplayText.Clean($"a{Family}", 9));
        Assert.Equal("a…", DisplayText.Clean($"a{Family}", 8));
        Assert.Equal($"a{Family}…", DisplayText.Clean($"a{Family}bc", 10));
        Assert.Equal("a…", DisplayText.Clean($"a{Family}bc", 9));
        Assert.Equal("…", DisplayText.Clean(Family, 7));
    }

    [Theory]
    [InlineData("e\u0301")] // é，重音是另一個字元
    [InlineData("🇹🇼")]
    [InlineData("👍🏽")]
    [InlineData("각")]
    public void Clean_DoesNotCutCombinedCharactersInHalf(string element)
    {
        for (var max = 1; max <= (element.Length * 3) + 1; max++)
        {
            var cleaned = DisplayText.Clean(element + element + element, max);

            Assert.True(cleaned.Length <= max);
            var kept = cleaned.EndsWith('…') ? cleaned[..^1] : cleaned;
            Assert.Equal(string.Concat(Enumerable.Repeat(element, kept.Length / element.Length)), kept);
        }
    }

    [Theory]
    [InlineData("測試環境好了，可以看了。「OK」、（1）…")]
    [InlineData("𠮷野家")]
    [InlineData("  前後的空白  ")]
    [InlineData("<b>不是</b> & 標籤")]
    [InlineData("")]
    public void Clean_KeepsNormalChineseText(string text) => Assert.Equal(text, DisplayText.Clean(text, 100));

    [Fact]
    public void Clean_ReplacesBrokenCharacters()
    {
        // 不能寫成 InlineData：屬性的參數存成 UTF-8，壞掉的字元在執行前就不見了
        Assert.Equal("a\uFFFD", DisplayText.Clean("a\uD83D", 100));
        Assert.Equal("\uFFFDb", DisplayText.Clean("\uDE00b", 100));
        Assert.Equal("\uFFFD😀", DisplayText.Clean("\uD83D😀", 100));

        // 拿掉中間的字元之後，兩半不能又變成一個 emoji
        Assert.Equal("\uFFFD\uFFFD", DisplayText.Clean("\uD83D\u0007\uDE00", 100));
    }

    [Theory]
    [InlineData("abc", 3, "abc")]
    [InlineData("abcd", 3, "ab…")]
    [InlineData("abc", 1, "…")]
    [InlineData("a", 1, "a")]
    [InlineData("abc\u0007\u202E", 3, "abc")] // 拿掉的字元不算長度
    [InlineData("a\r\nb", 3, "a b")]
    public void Clean_CountsTheEllipsis(string text, int maxLength, string expected) =>
        Assert.Equal(expected, DisplayText.Clean(text, maxLength));

    [Fact]
    public void Clean_IsNeverLongerThanAllowed()
    {
        var random = new Random(20261204);
        string[] parts = ["a", "字", "\r\n", "\u202E", "\u0301", "😀", "\uD83D", "\uDE00", "\u200D", Family, "🇹🇼", "\u0007", " "];
        for (var i = 0; i < 2000; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(20)).Select(_ => parts[random.Next(parts.Length)]));
            var max = random.Next(1, 30);

            var cleaned = DisplayText.Clean(text, max);

            Assert.True(cleaned.Length <= max);
            var whole = DisplayText.Clean(text, int.MaxValue);
            if (whole.Length <= max)
            {
                Assert.Equal(whole, cleaned);
                continue;
            }

            // 留下來的是開頭的幾個完整的字，而且下一個字真的放不下
            Assert.EndsWith("…", cleaned);
            var ends = StringInfo.ParseCombiningCharacters(whole).Skip(1).Append(whole.Length).Prepend(0).ToList();
            Assert.Equal(whole[..ends.Last(end => end <= max - 1)], cleaned[..^1]);
        }
    }

    [Fact]
    public void Clean_IsFast_ForVeryLongText()
    {
        string[] texts =
        [
            new('a', 5_000_000),
            new('\u202E', 5_000_000),
            "a" + new string('\u0301', 5_000_000), // 整段是同一個字
            string.Concat(Enumerable.Repeat("\r\n", 2_500_000)),
        ];
        var watch = Stopwatch.StartNew();

        Assert.All(texts, text => Assert.InRange(DisplayText.Clean(text, 100).Length, 0, 100));

        // 正常是 0.1 秒以內。每個字都從頭算一次的寫法要好幾分鐘
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Clean_RejectsInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => DisplayText.Clean(null!, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayText.Clean("a", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayText.Clean("a", -1));
    }
}
