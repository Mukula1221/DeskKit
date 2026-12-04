using DeskKit.Core.Plugins;

namespace DeskKit.Core.Tests;

/// <summary>macOS 和 Linux 的路徑規則。連結是假的，所以在 Windows 上也能檢查。</summary>
public sealed class RealPathTests
{
    private static string RealPathOf(string path, Dictionary<string, string> links) => RealPath.Of(path, links.GetValueOrDefault);

    [Fact]
    public void DotDot_GoesUpFromTheRealFolder_NotFromTheLink()
    {
        // current 是連結，真正的位置是 versions/1，所以 ../common 是 versions/common，不是 app/common
        var links = new Dictionary<string, string>
        {
            ["/r/link"] = "app/current/share",
            ["/r/app/current"] = "versions/1",
            ["/r/app/versions/1/share"] = "../common",
        };

        Assert.Equal("/r/app/versions/common/plugins", RealPathOf("/r/link/plugins", links));
        Assert.Equal("/r/app/versions/common", RealPathOf("/r/app/current/share", links));

        // 先把 current/.. 消掉的話，會算成 /r/app/x
        Assert.Equal("/r/app/versions/x", RealPathOf("/r/app/current/../x", links));
    }

    [Theory]
    [InlineData("/a/b", "/a/b")]
    [InlineData("/", "/")]
    [InlineData("/a//b/", "/a/b")]
    [InlineData("/a/./b/../c", "/a/c")]
    [InlineData("/../..", "/")]
    [InlineData("/a b/x:y/\\z", "/a b/x:y/\\z")]
    public void WithoutLinks_OnlyTheSpellingChanges(string path, string expected) => Assert.Equal(expected, RealPathOf(path, []));

    [Fact]
    public void AbsoluteTargets_StartAgainFromTheRoot()
    {
        var links = new Dictionary<string, string>
        {
            ["/tmp"] = "/private/tmp",
            ["/private/tmp/x"] = "/data/../tmp/y",
            ["/private/tmp/y"] = ".",
        };

        Assert.Equal("/private/tmp/z", RealPathOf("/tmp/z", links));
        Assert.Equal("/private/tmp/z", RealPathOf("/tmp/x/z", links));
    }

    [Fact]
    public void Links_AreFollowedOneLevelAtATime()
    {
        var links = Enumerable.Range(1, 40).ToDictionary(i => $"/l{i}", i => i == 40 ? "end" : $"l{i + 1}");
        Assert.Equal("/end", RealPathOf("/l1", links));

        links["/end"] = "/real";
        Assert.Contains("連結", Assert.Throws<IOException>(() => RealPathOf("/l1", links)).Message);
    }

    [Fact]
    public void LinksThatPointToEachOther_AreRefused()
    {
        Assert.Throws<IOException>(() => RealPathOf("/a/x", new() { ["/a"] = "b", ["/b"] = "a" }));
        Assert.Throws<IOException>(() => RealPathOf("/a", new() { ["/a"] = "a/a/a" }));
    }
}
