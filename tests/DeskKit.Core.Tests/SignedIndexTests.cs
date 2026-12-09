using DeskKit.Core.Updates;

namespace DeskKit.Core.Tests;

public sealed class SignedIndexTests
{
    [Theory]
    [InlineData("MyApp-1.2.0-full.nupkg")]
    [InlineData("a.nupkg")]
    [InlineData("demo_plugin-1.0.0.nupkg")]
    public void IsFileName_AcceptsPlainNames(string file) => Assert.True(SignedIndex.IsFileName(file, ".nupkg"));

    [Theory]
    [InlineData(".nupkg")]
    [InlineData("a.zip")]
    [InlineData("a.NUPKG")]
    [InlineData("../a.nupkg")]
    [InlineData("a..b.nupkg")]
    [InlineData("dir/a.nupkg")]
    [InlineData("dir\\a.nupkg")]
    [InlineData(".hidden.nupkg")]
    [InlineData("CON.nupkg")]
    [InlineData("a b.nupkg")]
    [InlineData("a.nupkg\n")]
    public void IsFileName_RejectsUnsafeNames(string file) => Assert.False(SignedIndex.IsFileName(file, ".nupkg"));

    [Fact]
    public void IsFileName_HasAMaximumLength()
    {
        Assert.True(SignedIndex.IsFileName(new string('a', SignedIndex.MaxFileLength - 6) + ".nupkg", ".nupkg"));
        Assert.False(SignedIndex.IsFileName(new string('a', SignedIndex.MaxFileLength - 5) + ".nupkg", ".nupkg"));
    }

    [Fact]
    public void IsSha256_OnlyLowercaseHex()
    {
        Assert.True(SignedIndex.IsSha256(new string('a', 64)));
        Assert.False(SignedIndex.IsSha256(new string('A', 64)));
        Assert.False(SignedIndex.IsSha256(new string('a', 63)));
        Assert.False(SignedIndex.IsSha256(new string('g', 64)));
        Assert.False(SignedIndex.IsSha256(new string('a', 64) + "\n"));
    }

    [Theory]
    [InlineData("https://github.com/owner/tool/releases")]
    [InlineData("https://github.com/owner/tool/releases/")]
    public void ReleaseAddress_Under_JoinsWithOneSlash(string source) =>
        Assert.Equal(new Uri("https://github.com/owner/tool/releases/latest/download/index.json"), ReleaseAddress.Under(new Uri(source), "latest/download/index.json"));

    [Fact]
    public void ReleaseAddress_Under_RejectsNull()
    {
        Assert.Throws<ArgumentNullException>(() => ReleaseAddress.Under(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => ReleaseAddress.Under(new Uri("https://github.com/"), null!));
    }
}
