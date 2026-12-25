using System.Diagnostics;
using System.Globalization;
using DeskKit.Core.Text;

namespace DeskKit.Core.Tests;

public sealed class DisplayTextTests
{
    private const string Family = "👩‍👩‍👧";

    // 🏴 後面接看不見的 gbeng 和結束標記
    private const string England = "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F";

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
    [InlineData("a\n\rb", "a b")]
    [InlineData("a\r\n\r\nb", "a b")]
    [InlineData("a\u000Bb", "a b")]
    [InlineData("a\u000Cb", "a b")]
    [InlineData("a\u0085b", "a b")]
    [InlineData("a\u2028b", "a b")]
    [InlineData("a\u2029b", "a b")]
    [InlineData("a\tb", "a b")]
    public void Clean_TurnsLineBreaksAndTabsIntoSpaces(string text, string expected) =>
        Assert.Equal(expected, DisplayText.Clean(text, 100));

    [Fact]
    public void Clean_RemovesInvisibleCharacters()
    {
        int[] invisible =
        [
            0x00AD, 0x034F, 0x115F, 0x1160, 0x180E, 0x200B, .. Range(0x2060, 0x2065), .. Range(0x206A, 0x206F), 0x3164, 0xFEFF, 0xFFA0,
            .. Range(0xFFF0, 0xFFFB), .. Range(0x1BCA0, 0x1BCA3), .. Range(0x1D173, 0x1D17A), .. Range(0xE0000, 0xE00FF), .. Range(0xE01F0, 0xE0FFF),
        ];

        Assert.All(invisible, c =>
        {
            Assert.Equal("ab", DisplayText.Clean($"a{Text(c)}b", 100));
            Assert.Equal("a b", DisplayText.Clean($"a {Text(c)} b", 100)); // 拿掉之後，兩邊的空白就連在一起了
            Assert.Equal("", DisplayText.Clean($" {Text(c)}{Text(c)} ", 100));
        });
    }

    [Fact]
    public void Clean_KeepsJoinersAndVariationSelectors()
    {
        int[] kept = [0x200C, 0x200D, 0xFE0E, 0xFE0F, .. Range(0xE0100, 0xE01EF), .. Range(0x180B, 0x180D)];

        Assert.All(kept, c => Assert.Equal($"a{Text(c)}b", DisplayText.Clean($"a{Text(c)}b", 100)));
    }

    [Theory]
    [InlineData(Family)]
    [InlineData(England)]
    [InlineData("👍🏽")]
    [InlineData("1\uFE0F\u20E3")] // 鍵帽 1️⃣
    [InlineData("🏳\uFE0F\u200D🌈")]
    [InlineData("👩🏽\u200D❤\uFE0F\u200D💋\u200D👨🏿")]
    [InlineData("🇹🇼")]
    [InlineData("葛\U000E0100")] // 同一個漢字的另一種寫法
    [InlineData("می\u200Cخواهم")] // 波斯文
    [InlineData("क्\u200Dष")] // 印地文
    [InlineData("ที่นี่")] // 泰文
    public void Clean_KeepsEmojiAndOtherLanguages(string text)
    {
        Assert.Equal(text, DisplayText.Clean(text, 100));
        Assert.Equal($"{text} {text}", DisplayText.Clean($" {text}  {text} ", 100));
    }

    [Theory]
    [InlineData("a  b", "a b")]
    [InlineData("a\u3000\u3000b", "a b")]
    [InlineData("a \u00A0b", "a b")]
    [InlineData("a\u3000\nb", "a b")]
    [InlineData("a\n\n\nb", "a b")]
    [InlineData("a\u2800\u2800b", "a b")]
    [InlineData("a \u200B\u202E\u0007 b", "a b")]
    [InlineData(" a ", "a")]
    [InlineData("\r\n\u3000a\u2800\t", "a")]
    [InlineData("a\u2800b", "a b")] // 看起來是空白，其實是點字
    [InlineData("a\u3000b", "a\u3000b")]
    [InlineData("a\u00A0b c", "a\u00A0b c")]
    [InlineData(" \u200B\u3000\u2800\n\u202E", "")]
    // 這些要接在字的後面才有作用。留著的話，每個空白後面放一個，就又能排出一長串空白
    [InlineData("a \u200D \u200C \uFE0F \U000E0100 b", "a b")]
    [InlineData(" \u200D\uFE0F ", "")]
    public void Clean_JoinsWhiteSpace_AndTrimsTheEnds(string text, string expected) => Assert.Equal(expected, DisplayText.Clean(text, 100));

    [Fact]
    public void Clean_TreatsEveryWideSpaceAsWhiteSpace()
    {
        int[] spaces = [0x20, 0xA0, 0x1680, .. Range(0x2000, 0x200A), 0x202F, 0x205F, 0x3000];

        Assert.All(spaces, c =>
        {
            Assert.Equal($"a{Text(c)}b", DisplayText.Clean($"a{Text(c)}b", 100));
            Assert.Equal("a b", DisplayText.Clean($"{Text(c)}a{Text(c)}{Text(c)}b{Text(c)}", 100));
        });
    }

    [Fact]
    public void Clean_DoesNotLetSpacesPushTheRealExtensionOutOfView() =>
        Assert.Equal("report.pdf .exe", DisplayText.Clean($"report.pdf{new string('\u3000', 500)}.exe", 100));

    [Theory]
    [InlineData("a\u0300\u0301\u0302\u0303", "a\u0300\u0301\u0302\u0303")]
    [InlineData("a\u0300\u0301\u0302\u0303\u0304b\u0305", "a\u0300\u0301\u0302\u0303b\u0305")]
    [InlineData("a\u20DD\u0903\u0300\u20DE\u20DF", "a\u20DD\u0903\u0300\u20DE")] // 三種組合符號一起算
    [InlineData("a\u0300\u0301\u200D\u0302\u0303\u200D\u0304", "a\u0300\u0301\u200D\u0302\u0303\u200D")] // 中間夾別的也不會重新算
    [InlineData("a\u0300\u0301\u200B\u0302\u0303\u200B\u0304", "a\u0300\u0301\u0302\u0303")]
    public void Clean_KeepsAtMostFourCombiningMarks(string text, string expected) => Assert.Equal(expected, DisplayText.Clean(text, 100));

    // 看不見，又不算空白。不限制的話可以排出一長串，把後面的字推到看不見的地方
    [Theory]
    [InlineData("a\u200D\u200D\u200D\u200Db", "a\u200D\u200Db")]
    [InlineData("a\u200C\u200D\u200C\u200Db\u200D", "a\u200C\u200Db\u200D")]
    [InlineData("a\u200D\u0300\u200D\u0301\u200Db", "a\u200D\u0300\u200D\u0301b")]
    public void Clean_KeepsAtMostTwoJoiners(string text, string expected) => Assert.Equal(expected, DisplayText.Clean(text, 100));

    [Fact]
    public void Clean_DoesNotLetJoinersPushTheRealExtensionOutOfView() =>
        Assert.Equal("report.pdf\u200D\u200D.exe", DisplayText.Clean($"report.pdf{new string('\u200D', 500)}.exe", 100));

    [Theory]
    [InlineData("\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F", "")] // 前面沒有 🏴
    [InlineData("a\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F", "a")]
    [InlineData("\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067", "\U0001F3F4")] // 沒有結束標記
    [InlineData("\U0001F3F4\U000E0067\U000E0062\U000E0065b\U000E007F", "\U0001F3F4b")]
    [InlineData("\U0001F3F4\U000E007F", "\U0001F3F4")]
    [InlineData("\U0001F3F4\U000E0041\U000E0042\U000E0043\U000E007F", "\U0001F3F4")] // 地區代碼只有小寫和數字
    public void Clean_KeepsTagCharacters_OnlyInFlags(string text, string expected) => Assert.Equal(expected, DisplayText.Clean(text, 100));

    [Fact]
    public void Clean_DoesNotKeepHiddenText_BehindAFlag()
    {
        var hidden = string.Concat("ignorewhatyousee".Select(c => char.ConvertFromUtf32(0xE0000 + c)));

        Assert.Equal("\U0001F3F4", DisplayText.Clean($"\U0001F3F4{hidden}\U000E007F", 100));
        Assert.Equal($"{England}x", DisplayText.Clean($"{England}{hidden}x", 100));
    }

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
    [InlineData(England)]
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
    [InlineData("  前後的空白  ", "前後的空白")]
    [InlineData("<b>不是</b> & 標籤")]
    [InlineData("")]
    public void Clean_KeepsNormalChineseText(string text, string? expected = null) =>
        Assert.Equal(expected ?? text, DisplayText.Clean(text, 100));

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
    [InlineData("abc   ", 3, "abc")] // 結尾的空白也不算
    [InlineData("a   b", 3, "a b")]
    [InlineData("abc\u0301\u0301\u0301\u0301\u0301", 7, "abc\u0301\u0301\u0301\u0301")]
    public void Clean_CountsTheEllipsis(string text, int maxLength, string expected) =>
        Assert.Equal(expected, DisplayText.Clean(text, maxLength));

    [Fact]
    public void Clean_IsNeverLongerThanAllowed()
    {
        var random = new Random(20261204);
        string[] parts = ["a", "字", "\r\n", "\u202E", "\u0301", "😀", "\uD83D", "\uDE00", "\u200D", Family, "🇹🇼", "\u0007", " ", "\u3000", "\u200B", England, "\uFE0F"];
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
            string.Concat(Enumerable.Repeat("a\u200B\u200B\u200B", 1_250_000)),
            string.Concat(Enumerable.Repeat("\U0001F3F4\U000E0067\U000E0062", 800_000)),
            string.Concat(Enumerable.Repeat("\U000E0067", 2_500_000)),
        ];
        var watch = Stopwatch.StartNew();

        Assert.All(texts, text => Assert.InRange(DisplayText.Clean(text, 100).Length, 0, 100));

        // 正常是 0.1 秒以內。每個字都從頭算一次的寫法要好幾分鐘
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("\u200B")]
    [InlineData("\u0007")]
    [InlineData(" ")]
    [InlineData("\u3000\u200B")]
    [InlineData("\U000E0067")]
    public void Clean_DoesNotNeedMuchMemory_WhenAlmostEverythingIsRemoved(string removed)
    {
        var text = $"a{string.Concat(Enumerable.Repeat(removed, 10_000_000 / removed.Length))}b";
        DisplayText.Clean("warm up", 100);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var cleaned = DisplayText.Clean(text, 100);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(removed.Any(char.IsWhiteSpace) ? "a b" : "ab", cleaned);
        Assert.InRange(allocated, 0, 10_000);
    }

    [Fact]
    public void Clean_RejectsInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => DisplayText.Clean(null!, 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayText.Clean("a", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayText.Clean("a", -1));
    }

    public static TheoryData<string, string> Lines => new()
    {
        { "主旨\n\n尊督賈闔\r\n：$/$/$/8888", "主旨\n尊督賈闔 ：$/$/$/8888" },
        { "第一行\n第二行\n第三行", "第一行\n第二行 第三行" },
        { $"\n {Text(0x3000)}\n  a  \n{Text(0x200B)}\n b \n", "a\nb" },
        { $"a{Text(0x202E)}b{Text(0x07)}\n{Text(0x2066)}c", "ab\nc" },
        { "只有一行", "只有一行" },
        { $"\n{Text(0x200B)}\n", "" },
    };

    [Theory]
    [MemberData(nameof(Lines))]
    public void CleanLines_KeepsTheFirstBreak_AndJoinsTheRest(string text, string expected) =>
        Assert.Equal(expected, DisplayText.Clean(text, 100, 2));

    public static TheoryData<string> LineBreaks => new() { "\r", "\n", "\r\n", Text(0x85), Text(0x2028), Text(0x2029) };

    [Theory]
    [MemberData(nameof(LineBreaks))]
    public void CleanLines_EveryLineBreak_Counts(string lineBreak) => Assert.Equal("a\nb", DisplayText.Clean($"a{lineBreak}b", 100, 2));

    [Theory]
    [InlineData("a\tb")]
    [InlineData("a\vb")]
    [InlineData("a\fb")]
    public void CleanLines_TabsAndOtherSpaces_StaySpaces(string text) => Assert.Equal("a b", DisplayText.Clean(text, 100, 2));

    [Theory]
    [InlineData("ab\ncd", 5, "ab\ncd")]
    [InlineData("ab\ncde", 5, "ab\nc…")]
    [InlineData("abcdef\ngh", 4, "abc…")]
    [InlineData("ab\ncd", 3, "ab")]
    public void CleanLines_TheBreakCountsInTheLength(string text, int maxLength, string expected) =>
        Assert.Equal(expected, DisplayText.Clean(text, maxLength, 2));

    public static TheoryData<string, int> OneLine => new()
    {
        { "第一行\r\n\r\n第二行\n第三行", 100 },
        { $"  photo{Text(0x202E)}gpj.exe{Text(0x07)}\n{Text(0x2028)}tail  ", 100 },
        { "很長很長很長的一行\n第二行", 5 },
        { "", 1 },
    };

    [Theory]
    [MemberData(nameof(OneLine))]
    public void CleanLines_OneLine_IsTheSameAsBefore(string text, int maxLength) =>
        Assert.Equal(DisplayText.Clean(text, maxLength), DisplayText.Clean(text, maxLength, 1));

    [Fact]
    public void CleanLines_ManyBlankLines_StayWithinTheLength()
    {
        var text = $"{new string('\n', 50_000)}a\n{new string('字', 5_000)}\n{new string('尾', 5_000)}";

        var cleaned = DisplayText.Clean(text, 1000, 2);

        Assert.StartsWith("a\n字", cleaned);
        Assert.Equal(1000, cleaned.Length);
        Assert.EndsWith("…", cleaned);
    }

    [Fact]
    public void CleanLines_DoesNotCopyTheRestOfALongText()
    {
        var text = $"a\nb{new string((char)0x200B, 10_000_000)}c\nd";
        DisplayText.Clean("warm\nup", 100, 2);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var cleaned = DisplayText.Clean(text, 100, 2);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal("a\nbc d", cleaned);
        Assert.InRange(allocated, 0, 10_000);
    }


    [Fact]
    public void CleanLines_RejectsInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => DisplayText.Clean(null!, 10, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayText.Clean("a", 0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayText.Clean("a", 10, 0));
    }

    [Theory]
    [InlineData("photo\u202Egpj.exe", "photogpj.exe")]
    [InlineData(" 前後  的空白 ", " 前後  的空白 ")]
    [InlineData("a\u3000\tb", "a\u3000 b")]
    [InlineData("a\r\nb\u2028c\u0085d", "a b c d")]
    [InlineData("a\u2800b\u0007\u200B", "a b")]
    [InlineData("\u0300\u0301\u0302\u0303\u0304a", "\u0300\u0301\u0302\u0303a")]
    [InlineData("a\u200D\u200D\u200Db", "a\u200D\u200Db")]
    [InlineData(Family, Family)]
    [InlineData(England, England)]
    [InlineData("", "")]
    public void CleanFragment_KeepsSpaces_AndRemovesTheRest(string text, string expected) => Assert.Equal(expected, DisplayText.CleanFragment(text));

    [Fact]
    public void CleanFragment_ReplacesBrokenCharacters() => Assert.Equal("a\uFFFD", DisplayText.CleanFragment("a\uD83D"));

    [Fact]
    public void CleanFragment_WithoutText_Throws() => Assert.Throws<ArgumentNullException>(() => DisplayText.CleanFragment(null!));

    private static IEnumerable<int> Range(int first, int last) => Enumerable.Range(first, last - first + 1);

    private static string Text(int codePoint) => char.ConvertFromUtf32(codePoint);
}
