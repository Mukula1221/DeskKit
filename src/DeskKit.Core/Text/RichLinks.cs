using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace DeskKit.Core.Text;

/// <summary>決定外面來的網址能不能變成 <see cref="RichLink"/>，以及要怎麼顯示給使用者看。可以從多個執行緒呼叫。</summary>
public static class RichLinks
{
    /// <summary>網址最長幾個字，超過的不當連結。</summary>
    public const int MaxTargetLength = 2000;

    /// <summary>一份內容最多幾個連結，超過的當成文字。</summary>
    public const int MaxLinks = 500;

    /// <summary>
    /// 只接受完整的 <c>https</c> 和 <c>http</c> 網址，而且沒有帳號密碼、不超過 <see cref="MaxTargetLength"/> 字。
    /// <c>mailto:</c>、<c>file:</c>、<c>javascript:</c>、相對網址都不行。主機名稱轉不成 punycode 的也不行。
    /// </summary>
    /// <remarks>
    /// <para>帳號密碼的網址可以騙人，例如 <c>https://bank.example@evil.example/</c> 看起來是 bank.example，其實打開 evil.example。</para>
    /// <para>回傳 true 的網址，<see cref="Uri.IdnHost"/> 一定讀得出來，而且只有 ASCII，拿去顯示或比對都看得出長得很像的假網域。</para>
    /// </remarks>
    /// <param name="target">外面來的網址。null 或空的回傳 false。</param>
    /// <param name="link">可以用的網址。</param>
    /// <returns>可以當連結就是 true。</returns>
    public static bool TryCreate(string? target, out Uri link)
    {
        link = null!;
        if (string.IsNullOrWhiteSpace(target) || target.Length > MaxTargetLength) return false;

        var trimmed = target.Trim();
        if (!TryParse(trimmed, out var parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp) return false;
        if (parsed.UserInfo.Length > 0 || string.IsNullOrEmpty(parsed.Host)) return false;

        // 有些寫法 .NET 讀得懂，但不是 // 開頭，例如 https:example.com，瀏覽器的理解可能不一樣
        if (!trimmed.StartsWith(parsed.Scheme + "://", StringComparison.OrdinalIgnoreCase)) return false;
        if (AsciiHost(parsed) is null) return false;

        link = parsed;
        return true;
    }

    /// <summary>
    /// 給使用者看的網址：主機用 punycode（<c>xn--</c>），長得很像的假網域才看得出來。轉不了的主機，英文以外的字寫成 <c>%</c> 開頭的編碼。
    /// 超過 <paramref name="maxLength"/> 字的用「…」截掉。
    /// </summary>
    /// <param name="link">網址。</param>
    /// <param name="maxLength">最多幾個字，包含結尾的 …。</param>
    /// <returns>顯示用的網址。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="link"/> 是 null。</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> 小於 1。</exception>
    public static string Display(Uri link, int maxLength = 300)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        var text = new StringBuilder();
        text.Append(link.Scheme).Append("://").Append(AsciiHost(link) ?? Uri.EscapeDataString(link.Host));
        if (!link.IsDefaultPort) text.Append(':').Append(link.Port);
        text.Append(link.PathAndQuery).Append(link.Fragment);
        return DisplayText.Clean(text.ToString(), maxLength);
    }

    private static bool TryParse(string text, [NotNullWhen(true)] out Uri? link)
    {
        try
        {
            return Uri.TryCreate(text, UriKind.Absolute, out link);
        }
        catch (IndexOutOfRangeException)
        {
            // .NET 的 bug：// 後面接一個改變文字方向的字元會丟例外，不是回傳 false
            link = null;
            return false;
        }
    }

    // 轉不成 punycode 的回傳 null。https://ü-.example 這種 Uri 收得下，讀 IdnHost 才丟例外。
    // https://-a.аpple.com 這種不會丟例外，但是西里爾字母的 а 原樣留著，看不出是假的
    private static string? AsciiHost(Uri link)
    {
        try
        {
            return link.IdnHost is var host && host.All(char.IsAscii) ? host : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }
}
