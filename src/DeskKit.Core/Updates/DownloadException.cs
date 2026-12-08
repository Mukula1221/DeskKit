namespace DeskKit.Core.Updates;

/// <summary>下載為什麼失敗。呼叫的程式用它決定要不要之後再試，給使用者看的文字也由呼叫的程式組。</summary>
public enum DownloadFailure
{
    /// <summary>連不上、整次超過時間，或太久沒有收到資料。多半是網路的問題，之後再試可能就好了。看 <see cref="DownloadException.Network"/>。</summary>
    Network,

    /// <summary>伺服器回了錯誤，或轉址超過 5 次。看 <see cref="DownloadException.StatusCode"/>。</summary>
    Http,

    /// <summary>伺服器的憑證驗證不過，沒有連線。</summary>
    Certificate,

    /// <summary>收到的資料超過上限。</summary>
    TooLarge,

    /// <summary>檔案的大小或 SHA-256 和預期的不一樣。</summary>
    HashMismatch,

    /// <summary>網址或轉址的網址不是 https。</summary>
    UnsafeAddress,
}

/// <summary><see cref="DownloadFailure.Network"/> 是哪一種，給 log 用。</summary>
public enum NetworkProblem
{
    /// <summary>沒有網路、找不到主機、連線被拒或連線中斷。</summary>
    Unreachable,

    /// <summary>整次下載超過時間上限。</summary>
    TimedOut,

    /// <summary>太久沒有收到任何資料。</summary>
    Stalled,
}

/// <summary><see cref="Downloader"/> 下載失敗。呼叫的人取消時不丟這個，丟 <see cref="OperationCanceledException"/>。</summary>
public sealed class DownloadException : Exception
{
    /// <summary>建立例外。</summary>
    /// <param name="failure">哪一類失敗。</param>
    /// <param name="message">給 log 看的說明。</param>
    /// <param name="statusCode">伺服器回的狀態碼，沒有的話是 null。</param>
    /// <param name="network">網路失敗是哪一種，不是網路失敗的話是 null。</param>
    /// <param name="innerException">原本的例外。</param>
    public DownloadException(DownloadFailure failure, string message, int? statusCode = null, NetworkProblem? network = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Failure = failure;
        StatusCode = statusCode;
        Network = network;
    }

    /// <summary>哪一類失敗。</summary>
    public DownloadFailure Failure { get; }

    /// <summary>伺服器回的狀態碼。<see cref="DownloadFailure.Http"/> 一定有。</summary>
    public int? StatusCode { get; }

    /// <summary><see cref="DownloadFailure.Network"/> 是哪一種，其他類是 null。</summary>
    public NetworkProblem? Network { get; }
}
