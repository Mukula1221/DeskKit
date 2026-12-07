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

    [Fact]
    public void Display_IsShortened() =>
        Assert.Equal(300, RichLinks.Display(new Uri("https://example.com/" + new string('a', 1000))).Length);

    [Fact]
    public void Display_KeepsPort() => Assert.Equal("https://example.com:8443/a", RichLinks.Display(new Uri("https://example.com:8443/a")));
}
