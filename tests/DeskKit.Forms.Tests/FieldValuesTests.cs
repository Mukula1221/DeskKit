namespace DeskKit.Forms.Tests;

public class FieldValuesTests
{
    private static FieldValues Values(params (string Key, string Value)[] pairs) =>
        new(pairs.ToDictionary(p => p.Key, p => p.Value), key => key == "password" ? "s3cret" : null);

    [Fact] public void Toggle_IsTrue_OnlyForTrue() { Assert.True(Values(("a", "true")).Toggle("a")); Assert.False(Values(("a", "")).Toggle("a")); Assert.False(Values().Toggle("a")); }

    [Fact] public void List_ReadsJsonArray() => Assert.Equal(["x,1", "y"], Values(("a", """["x,1","y"]""")).List("a"));

    [Fact] public void List_IsEmpty_WhenMissing() => Assert.Empty(Values().List("a"));

    [Fact] public void Url_RejectsHttp() => Assert.Throws<FormatException>(() => Values(("a", "http://example.com")).Url("a"));

    [Fact] public void ToString_DoesNotShowSecrets() => Assert.DoesNotContain("s3cret", Values(("a", "b")).ToString());

    [Fact] public void Text_ReturnsTheValue_OrEmptyWhenMissing()
    {
        Assert.Equal("hello", Values(("a", "hello")).Text("a"));
        Assert.Equal("", Values().Text("a"));
    }

    [Fact] public void Url_ReturnsAnHttpsAddress() =>
        Assert.Equal("https://example.com/path", Values(("a", "https://example.com/path")).Url("a").AbsoluteUri);

    [Fact] public void Url_Throws_WhenMissing() => Assert.Throws<FormatException>(() => Values().Url("a"));

    [Fact] public void Secret_ReadsFromTheSecretReader_NotFromValues()
    {
        var values = Values(("password", "plain-in-values"));

        Assert.Equal("s3cret", values.Secret("password"));
        Assert.Null(values.Secret("other"));
    }
}
