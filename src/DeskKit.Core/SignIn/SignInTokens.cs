namespace DeskKit.Core.SignIn;

/// <summary>登入之後拿到的東西。兩個都和密碼一樣，不要寫進 log 或設定檔。<see cref="object.ToString"/> 不含內容。</summary>
/// <param name="accessToken">通行碼，拿來用那個服務，通常一小時左右失效。</param>
/// <param name="refreshToken">長期的登入資料，用來換新的通行碼。服務沒有給的話是 null。</param>
/// <param name="expiresAt">通行碼什麼時候失效。</param>
public sealed class SignInTokens(string accessToken, string? refreshToken, DateTimeOffset expiresAt)
{
    /// <summary>通行碼，拿來用那個服務，通常一小時左右失效。</summary>
    public string AccessToken { get; } = accessToken;

    /// <summary>長期的登入資料，交給 <see cref="BrowserSignIn.RenewAsync"/> 換新的通行碼。存在 <see cref="Secrets.ISecretStore"/>。服務沒有給的話是 null。</summary>
    public string? RefreshToken { get; } = refreshToken;

    /// <summary>通行碼什麼時候失效。服務沒有說的話，當成一小時後。</summary>
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
}
