using System.Net;

namespace DeskKit.Core.Updates;

/// <summary>把 <see cref="DownloadException"/> 換成給使用者看的原因，接在「檢查更新失敗：」這種字後面。</summary>
public static class DownloadErrors
{
    /// <summary>連不上、太久沒有進度、整次逾時都用這一句。</summary>
    public const string Unreachable = "連不到 GitHub，請確認網路";

    /// <summary>給使用者看的原因。</summary>
    /// <param name="error">下載時丟的例外。</param>
    /// <param name="notFound">GitHub 回 404 時的原因，例如「GitHub 上找不到插件的資料」。</param>
    /// <param name="tampered">檔案太大或 SHA-256 不對時的原因，例如「下載的插件檔不完整或被改過，沒有使用」。</param>
    /// <exception cref="ArgumentNullException">任何參數是 null。</exception>
    public static string Reason(DownloadException error, string notFound, string tampered)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(notFound);
        ArgumentNullException.ThrowIfNull(tampered);

        return error switch
        {
            { Failure: DownloadFailure.Network } => Unreachable,
            { Failure: DownloadFailure.Certificate } => "GitHub 的憑證有問題，沒有連線",
            { Failure: DownloadFailure.Http, StatusCode: (int)HttpStatusCode.ProxyAuthenticationRequired } => "公司的 proxy 擋住了連線",
            { Failure: DownloadFailure.Http, StatusCode: (int)HttpStatusCode.NotFound } => notFound,
            { Failure: DownloadFailure.Http, StatusCode: { } status } => $"GitHub 回應錯誤（{status}）",
            { Failure: DownloadFailure.Http } => "GitHub 回應錯誤",
            { Failure: DownloadFailure.UnsafeAddress } => "下載的網址不安全，沒有下載",
            _ => tampered,
        };
    }

    /// <summary>是不是網路失敗：連不上、太久沒有進度、整次逾時。網路失敗通常不算進連續失敗的次數。</summary>
    /// <param name="error">任何例外。</param>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> 是 null。</exception>
    public static bool IsNetwork(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error is DownloadException { Failure: DownloadFailure.Network };
    }
}
