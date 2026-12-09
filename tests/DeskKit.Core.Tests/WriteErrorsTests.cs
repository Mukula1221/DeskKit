using DeskKit.Core.Storage;

namespace DeskKit.Core.Tests;

public sealed class WriteErrorsTests
{
    public static TheoryData<string, string?> Reasons => new()
    {
        { "沒有權限", "沒有權限寫入插件資料夾，或檔案被其他程式使用中" },
        { "存取被拒", "沒有權限寫入插件資料夾，或檔案被其他程式使用中" },
        { "共用違規", "檔案被其他程式使用中，可能是防毒軟體" },
        { "鎖定違規", "檔案被其他程式使用中，可能是防毒軟體" },
        { "磁碟滿了", "磁碟空間不夠" },
        { "磁碟滿了（handle）", "磁碟空間不夠" },
        { "認不得", null },
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public void Reason_ExplainsKnownProblems(string what, string? reason)
    {
        Exception error = what switch
        {
            "沒有權限" => new UnauthorizedAccessException("x"),
            "存取被拒" => new IOException("x", unchecked((int)0x80070005)),
            "共用違規" => new IOException("x", unchecked((int)0x80070020)),
            "鎖定違規" => new IOException("x", unchecked((int)0x80070021)),
            "磁碟滿了" => new IOException("x", unchecked((int)0x80070070)),
            "磁碟滿了（handle）" => new IOException("x", unchecked((int)0x80070027)),
            "認不得" => new IOException("x"),
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        };

        Assert.Equal(reason, WriteErrors.Reason(error, "插件資料夾"));
    }

    [Fact]
    public void Reason_UsesTheGivenFolder() =>
        Assert.Equal("沒有權限寫入資料夾，或檔案被其他程式使用中", WriteErrors.Reason(new UnauthorizedAccessException("x"), "資料夾"));

    [Fact]
    public void NullArguments_AreRejected()
    {
        Assert.Throws<ArgumentNullException>(() => WriteErrors.Reason(null!, "資料夾"));
        Assert.Throws<ArgumentNullException>(() => WriteErrors.Reason(new IOException("x"), null!));
    }
}
