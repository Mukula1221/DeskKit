using DeskKit.Core.Updates;

namespace DeskKit.Core.Tests;

public sealed class DownloadErrorsTests
{
    private const string NotFound = "GitHub 上找不到資料";
    private const string Tampered = "下載的檔案被改過";

    public static TheoryData<string, string> Reasons => new()
    {
        { "連不上", "連不到 GitHub，請確認網路" },
        { "逾時", "連不到 GitHub，請確認網路" },
        { "憑證", "GitHub 的憑證有問題，沒有連線" },
        { "407", "公司的 proxy 擋住了連線" },
        { "404", NotFound },
        { "503", "GitHub 回應錯誤（503）" },
        { "沒有狀態碼", "GitHub 回應錯誤" },
        { "不是 https", "下載的網址不安全，沒有下載" },
        { "太大", Tampered },
        { "雜湊", Tampered },
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public void Reason_ExplainsEachProblem(string what, string reason)
    {
        var error = what switch
        {
            "連不上" => new DownloadException(DownloadFailure.Network, "x", network: NetworkProblem.Unreachable),
            "逾時" => new DownloadException(DownloadFailure.Network, "x", network: NetworkProblem.TimedOut),
            "憑證" => new DownloadException(DownloadFailure.Certificate, "x"),
            "407" => new DownloadException(DownloadFailure.Http, "x", 407),
            "404" => new DownloadException(DownloadFailure.Http, "x", 404),
            "503" => new DownloadException(DownloadFailure.Http, "x", 503),
            "沒有狀態碼" => new DownloadException(DownloadFailure.Http, "x"),
            "不是 https" => new DownloadException(DownloadFailure.UnsafeAddress, "x"),
            "太大" => new DownloadException(DownloadFailure.TooLarge, "x"),
            "雜湊" => new DownloadException(DownloadFailure.HashMismatch, "x"),
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        };

        Assert.Equal(reason, DownloadErrors.Reason(error, NotFound, Tampered));
    }

    [Fact]
    public void Unreachable_IsTheNetworkReason() =>
        Assert.Equal(DownloadErrors.Unreachable, DownloadErrors.Reason(new DownloadException(DownloadFailure.Network, "x"), NotFound, Tampered));

    [Fact]
    public void IsNetwork_OnlyForNetworkFailures()
    {
        Assert.True(DownloadErrors.IsNetwork(new DownloadException(DownloadFailure.Network, "x", network: NetworkProblem.Stalled)));
        Assert.False(DownloadErrors.IsNetwork(new DownloadException(DownloadFailure.Http, "x", 503)));
        Assert.False(DownloadErrors.IsNetwork(new IOException("x")));
    }

    [Fact]
    public void NullArguments_AreRejected()
    {
        var error = new DownloadException(DownloadFailure.Network, "x");
        Assert.Throws<ArgumentNullException>(() => DownloadErrors.Reason(null!, NotFound, Tampered));
        Assert.Throws<ArgumentNullException>(() => DownloadErrors.Reason(error, null!, Tampered));
        Assert.Throws<ArgumentNullException>(() => DownloadErrors.Reason(error, NotFound, null!));
        Assert.Throws<ArgumentNullException>(() => DownloadErrors.IsNetwork(null!));
    }
}
