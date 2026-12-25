using DeskKit.Core.Text;

namespace DeskKit.Core.Tests;

public sealed class RichLinksTests
{
    [Theory]
    [InlineData("https://example.com/a?b=1#c")]
    [InlineData("http://example.com")]
    [InlineData("  https://example.com  ")]
    public void HttpAndHttps_AreLinks(string target) => Assert.True(RichLinks.TryCreate(target, out _));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("/relative")]
    [InlineData("ftp://example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pass@example.com")]
    [InlineData("https://bank.example@evil.example/")]
    [InlineData("https:example.com")]
    public void OtherTargets_AreNotLinks(string? target) => Assert.False(RichLinks.TryCreate(target, out _));

    [Fact]
    public void Display_UsesPunycode_ForLookAlikeHosts()
    {
        Assert.True(RichLinks.TryCreate("https://аpple.example/登入", out var link));

        Assert.StartsWith("https://xn--", RichLinks.Display(link));
    }

    // 訊息和信裡的連結什麼都可能寫。這幾種 .NET 的 Uri 會丟例外，不是回傳 false
    public static TheoryData<string> TargetsThatBreakUri => new() { "//\u202E", "//\u200E", @"\\" + "\u200F", @"/\" + "\u2066" };

    [Theory]
    [MemberData(nameof(TargetsThatBreakUri))]
    public void TargetsThatBreakUri_AreNotLinks(string target) => Assert.False(RichLinks.TryCreate(target, out _));

    // Uri 收得下，但是轉不成連線用的主機名稱
    [Theory]
    [InlineData("https://ü-.example/")]
    [InlineData("https://a\u0378.example/")]
    [InlineData("https://\u00AD/")]
    [InlineData("https://\uFFFD.example/")]
    public void HostsThatCannotBeConverted_AreNotLinks(string target) => Assert.False(RichLinks.TryCreate(target, out _));

    // 有一段是 - 開頭時，.NET 不轉成 xn--，看起來就和真的 apple 一樣
    [Theory]
    [InlineData("https://-a.аpple.example/")]
    [InlineData("https://-аpple.example/")]
    public void LookAlikeHosts_ThatStayUnconverted_AreNotLinks(string target) => Assert.False(RichLinks.TryCreate(target, out _));

    [Theory]
    [InlineData("https://ü-.example/a", "https://%C3%BC-.example/a")]
    [InlineData("https://-a.аpple.example/", "https://-a.%D0%B0pple.example/")]
    public void Display_ShowsHostsThatCannotBeConverted_Escaped(string address, string expected) =>
        Assert.Equal(expected, RichLinks.Display(new Uri(address)));

    [Fact]
    public void Display_IsShortened() =>
        Assert.Equal(300, RichLinks.Display(new Uri("https://example.com/" + new string('a', 1000))).Length);

    [Fact]
    public void Display_KeepsPort() => Assert.Equal("https://example.com:8443/a", RichLinks.Display(new Uri("https://example.com:8443/a")));
}
