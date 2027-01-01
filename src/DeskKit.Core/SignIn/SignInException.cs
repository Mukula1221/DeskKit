namespace DeskKit.Core.SignIn;

/// <summary>登入為什麼沒有成功。給使用者看的文字由呼叫的程式組。</summary>
public enum SignInFailure
{
    /// <summary>使用者在網頁上按了取消或不同意。</summary>
    Declined,

    /// <summary>超過 <see cref="BrowserSignIn.Patience"/> 還沒登入完，可能關掉了瀏覽器。</summary>
    TimedOut,

    /// <summary>長期的登入資料不能用了，例如太久沒用、改過密碼，或使用者在網站上收回了權限。要請使用者重新登入。</summary>
    Expired,

    /// <summary>連不上、逾時、服務暫時出錯，或中間的 proxy 擋住了。之後再試可能就好了，不用重新登入。</summary>
    Network,

    /// <summary>服務拒絕了，例如註冊的資料不對。再試也一樣。</summary>
    Refused,
}

/// <summary><see cref="BrowserSignIn"/> 登入或換新失敗。呼叫的人取消時不丟這個，丟 <see cref="OperationCanceledException"/>。</summary>
/// <param name="failure">哪一類失敗。</param>
/// <param name="message">給 log 看的說明，不含通行碼和帳號。</param>
/// <param name="code">服務給的錯誤代碼，例如 <c>invalid_grant</c>。</param>
/// <param name="description">服務給的說明。</param>
/// <param name="innerException">原本的例外。</param>
public sealed class SignInException(
    SignInFailure failure, string message, string? code = null, string? description = null, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>哪一類失敗。</summary>
    public SignInFailure Failure { get; } = failure;

    /// <summary>服務給的錯誤代碼，例如 <c>invalid_grant</c>，整理過。沒有的話是 null。</summary>
    public string? Code { get; } = code;

    /// <summary>服務給的說明，整理過，多半是英文。裡面可能有使用者的帳號，不要寫進 log。沒有的話是 null。</summary>
    public string? Description { get; } = description;
}
