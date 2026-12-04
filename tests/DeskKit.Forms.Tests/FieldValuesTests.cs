using System.Text.Json;

namespace DeskKit.Forms.Tests;

public class FieldValuesTests
{
    // 用名稱對應，不直接當參數：壞掉的字元（只有一半的 surrogate）放進測試的參數，執行前就可能變成別的字
    private static readonly Dictionary<string, string> Broken = new()
    {
        ["不是 JSON"] = "不是 JSON",
        ["沒寫完"] = "[",
        ["物件"] = "{}",
        ["字串"] = "\"a\"",
        ["有數字"] = """["a", 1]""",
        ["有 null"] = """["a", null]""",
        ["壞掉的字元"] = $"""["{(char)0xD83D}"]""",
        ["用跳脫寫的壞掉的字元"] = """["\uD83D"]""",
    };

    public static TheoryData<string> BrokenLists => [.. Broken.Keys];

    public static string BrokenList(string name) => Broken[name];

    private static FieldValues Values(params (string Key, string Value)[] pairs) =>
        new(pairs.ToDictionary(p => p.Key, p => p.Value), key => key == "password" ? "s3cret" : null);

    [Fact] public void Toggle_IsTrue_OnlyForTrue() { Assert.True(Values(("a", "true")).Toggle("a")); Assert.False(Values(("a", "")).Toggle("a")); Assert.False(Values().Toggle("a")); }

    [Fact] public void List_ReadsJsonArray() => Assert.Equal(["x,1", "y"], Values(("a", """["x,1","y"]""")).List("a"));

    [Fact] public void List_IsEmpty_WhenMissing() => Assert.Empty(Values().List("a"));

    [Theory, InlineData(""), InlineData(" "), InlineData("[]"), InlineData("null")]
    public void List_IsEmpty_WhenNothingIsSelected(string value) => Assert.Empty(Values(("a", value)).List("a"));

    [Theory, MemberData(nameof(BrokenLists))]
    public void List_ThrowsJsonException_WhenItIsNotAListOfStrings(string name) =>
        Assert.ThrowsAny<JsonException>(() => Values(("a", BrokenList(name))).List("a"));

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
