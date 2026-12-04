using System.Diagnostics.CodeAnalysis;

namespace DeskKit.Forms;

/// <summary>檢查網址。<see cref="FormRules"/> 和 <see cref="FieldValues"/> 用同一個，檢查過的網址才一定讀得出來。</summary>
internal static class HttpsAddress
{
    /// <summary>讀出網址。</summary>
    /// <param name="value">使用者填的文字。</param>
    /// <param name="address">沒有問題時是網址，有問題時是 null。</param>
    /// <returns>給使用者看的問題，不含 <paramref name="value"/>，因為裡面可能有密碼。沒有問題就是 null。</returns>
    public static string? FindProblem(string value, out Uri? address)
    {
        address = null;
        if (!TryCreate(value, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return "只接受 https 開頭的網址";
        if (!HasUsableHost(uri))
            return "網址的主機名稱不正確";

        // https://chat.example.com@evil.example/ 看起來像前面那一台，其實會連到後面那一台。
        // 用 UserInfo 的話，只寫 @ 沒有帳號時是空的，看不出來，所以連 @ 一起讀
        if (uri.GetComponents(UriComponents.UserInfo | UriComponents.KeepDelimiter, UriFormat.UriEscaped).Length > 0)
            return "網址不能包含帳號或密碼";

        address = uri;
        return null;
    }

    private static bool TryCreate(string value, [NotNullWhen(true)] out Uri? uri)
    {
        try
        {
            return Uri.TryCreate(value, UriKind.Absolute, out uri);
        }
        catch (IndexOutOfRangeException)
        {
            // .NET 的 bug：某些文字會丟例外，不是回傳 false，例如 // 後面接一個改變文字方向的字元
            uri = null;
            return false;
        }
    }

    // https://ü-.example 這種主機名稱 Uri 收得下，要轉成連線用的 IdnHost 時才丟例外
    private static bool HasUsableHost(Uri uri)
    {
        try
        {
            return uri.IdnHost.Length > 0;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }
}
