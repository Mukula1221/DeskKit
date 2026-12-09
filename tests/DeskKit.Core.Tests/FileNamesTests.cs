using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class FileNamesTests
{
    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("nul.txt")]
    [InlineData("COM1")]
    [InlineData("com¹.log")]
    [InlineData("LPT9.dat")]
    [InlineData("con .txt")]
    [InlineData("Aux.tar.gz")]
    public void DeviceNames_AreFound(string name) => Assert.True(FileNames.IsDeviceName(name));

    [Theory]
    [InlineData("CONSOLE")]
    [InlineData("a.txt")]
    [InlineData("COM")]
    [InlineData("LPT10")]
    [InlineData("my.con")]
    [InlineData("")]
    public void OtherNames_AreNot(string name) => Assert.False(FileNames.IsDeviceName(name));

    [Fact]
    public void Null_IsRejected() => Assert.Throws<ArgumentNullException>(() => FileNames.IsDeviceName(null!));
}
