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

    // 網址裡的帳號和密碼，以及會讓人看錯伺服器的寫法
    public static TheoryData<string> AddressesWithUserInfo =>
    [
        "https://user:hunter2@host/", "https://user@host/", "https://:hunter2@host/", "https://@host/", "https://:@host/",
        "https://chat.example.com@evil.example/", "https://chat.example.com:443@evil.example/", @"https:\\user@host/", " HTTPS://USER@HOST/ ",
    ];

    [Theory, MemberData(nameof(AddressesWithUserInfo))]
    public void Url_RejectsUserInfo(string address) => Assert.Throws<FormatException>(() => Values(("a", address)).Url("a"));

    // 前兩個會讓 .NET 的 Uri.TryCreate 丟 IndexOutOfRangeException，不是回傳 false。
    // 最後一個 Uri 收得下，但是主機名稱不能轉成連線用的樣子，讀 IdnHost 時才丟例外
    public static TheoryData<string> AddressesThatBreakUri => ["//\u202E", "\\\\\u202E", "https://ü-.example/"];

    [Theory, MemberData(nameof(AddressesThatBreakUri))]
    public void Url_RejectsAddressesThatBreakUri(string address) => Assert.Throws<FormatException>(() => Values(("a", address)).Url("a"));

    [Theory]
    [InlineData("https://user:hunter2@host/")]
    [InlineData("http://user:hunter2@host/")]
    [InlineData("user:hunter2@host")]
    public void Url_TheMessageDoesNotShowTheValue(string address)
    {
        // 例外會寫進 log，網址裡可能有密碼
        var error = Assert.Throws<FormatException>(() => Values(("server-field", address)).Url("server-field")).ToString();

        Assert.DoesNotContain("hunter2", error);
        Assert.DoesNotContain("user", error);
        Assert.Contains("server-field", error);
    }

    [Fact]
    public void ToString_DoesNotShowSecrets()
    {
        // 密碼從 readSecret 來，也可能被放錯地方或寫在網址裡
        var text = Values(("password", "in-the-values"), ("server", "https://user:in-the-address@host/"), ("account", "ming")).ToString();

        Assert.All(["s3cret", "in-the-values", "in-the-address", "ming", "host"], secret => Assert.DoesNotContain(secret, text));
        Assert.Contains("3", text);
    }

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
